using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Infrastructure.MediaServers;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Compat;
using Bigarr.Api.Tests.Hosting;
using Bigarr.Domain.Auth;
using Bigarr.Domain.MediaServers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Auth;

/// <summary>
/// Signing in with Plex when several servers are set up and one of them does not answer. The first server listed is
/// always the bad one, "bad"; the second, "good", answers. A server's silence never lets anyone in, and never keeps out
/// someone another server vouches for.
/// </summary>
public sealed class PlexSignInServersTests
{
    /// <summary>The media servers' timeout here (30 s in the app): long enough to tell waiting from not waiting.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);

    [Theory]
    [InlineData("hang")]
    [InlineData("refuse")]
    [InlineData("401")]
    [InlineData("500")]
    public async Task Who_gets_in_does_not_depend_on_the_server_that_fails(string bad)
    {
        await using var env = await Env.StartAsync(bad, "good");
        var people = (from kind in new[] { "new", "known", "disabled", "admin" }
                      from access in new[] { "good", "bad", "bad good", "" }
                      select (Kind: kind, Access: access)).Index().ToList();
        var signIns = new List<(string Kind, string Access, long Id, Func<Task<(string Status, TimeSpan Took)>> Finish)>();
        foreach (var (index, (kind, access)) in people)
        {
            var account = new FakePlexTvSignIn.Account(5000 + index, $"person{index:00}", $"person{index}@example.invalid", "https://plex.tv/users/person/avatar");
            await env.KnowAsync(account, kind);
            env.PlexTv.Share(account, access.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            signIns.Add((kind, access, account.Id, await env.StartSignInAsync(account)));
        }

        var results = await Task.WhenAll(signIns.Select(s => s.Finish()));

        using var scope = env.Factory.Services.CreateScope();
        var links = await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().ExternalLogins.Include(l => l.User).ToListAsync();
        foreach (var ((kind, access, id, _), (status, took)) in signIns.Zip(results))
        {
            var who = $"{kind}, shared: '{access}'";
            var confirmed = access.Contains("good", StringComparison.Ordinal);
            var expected = kind switch
            {
                "disabled" => "userDisabled",
                "admin" => "signedIn", // whatever the servers say
                _ => confirmed ? "signedIn" : "noServerAccess",
            };
            Assert.Equal((who, expected), (who, status));

            var link = links.SingleOrDefault(l => l.ExternalId == id.ToString(CultureInfo.InvariantCulture));
            Assert.Equal((who, kind != "new" || confirmed), (who, link is not null));
            if (link is not null)
            {
                Assert.Equal((who, kind == "admin" ? UserRole.Admin : UserRole.User), (who, link.User.Role));
                Assert.Equal((who, kind == "disabled"), (who, link.User.IsDisabled));
                Assert.Equal((who, status == "signedIn"), (who, link.LastLoginAt is not null && link.User.LastLoginAt is not null));
            }

            if (bad == "hang" && !confirmed)
            {
                // No server confirms: the silent one is still waited for.
                Assert.True(took >= Timeout - TimeSpan.FromMilliseconds(100), $"{who}: {took}");
            }
            else
            {
                Assert.True(took < Timeout, $"{who}: {took}");
            }
        }
    }

    [Fact]
    public async Task A_server_that_answers_nonsense_does_not_keep_out_someone_another_server_vouches_for()
    {
        await using var env = await Env.StartAsync("nonsense", "good");
        env.PlexTv.Share(FakePlexTvSignIn.Friend, "good");

        Assert.Equal("signedIn", (await env.SignInAsync()).Status);
    }

    [Theory]
    [InlineData("hang", "hang")]
    [InlineData("hang", "401")]
    [InlineData("refuse", "500")]
    [InlineData("noid", "refuse")]
    public async Task When_no_server_answers_access_stays_unknown(string first, string second)
    {
        await using var env = await Env.StartAsync(first, second);
        env.PlexTv.Share(FakePlexTvSignIn.Friend, "bad", "good");

        Assert.Equal("accessUnknown", (await env.SignInAsync()).Status);
        Assert.DoesNotContain(env.PlexTv.Requests, r => r.Path == "/api/v2/resources");
    }

    [Fact]
    public async Task When_plex_tv_does_not_list_the_servers_access_stays_unknown()
    {
        await using var env = await Env.StartAsync("hang", "good");
        env.PlexTv.Share(FakePlexTvSignIn.Friend, "bad", "good");
        env.PlexTv.ResourcesDown = true;

        Assert.Equal("accessUnknown", (await env.SignInAsync()).Status);
    }

    [Fact]
    public async Task A_slow_server_that_is_the_only_one_shared_is_waited_for()
    {
        await using var env = await Env.StartAsync("slow", "good", "good", "refuse", "500");
        env.PlexTv.Share(FakePlexTvSignIn.Friend, "bad");

        Assert.Equal("signedIn", (await env.SignInAsync()).Status);
        Assert.Single(env.PlexTv.Requests, r => r.Path == "/api/v2/resources");
    }

    /// <summary>Plex servers, each with a behaviour; the first one's id is "bad", the others' "good".</summary>
    private sealed class Env(FakePlexTvSignIn plexTv, BigarrApiFactory factory, List<FakeHttpServer> servers) : IAsyncDisposable
    {
        public FakePlexTvSignIn PlexTv => plexTv;

        public BigarrApiFactory Factory => factory;

        public static async Task<Env> StartAsync(params string[] behaviours)
        {
            var plexTv = await FakePlexTvSignIn.StartAsync();
            var factory = new ShortTimeoutFactory(plexTv.Url);
            var env = new Env(plexTv, factory, []);
            var admin = await CompatTestHelpers.SessionAsync(factory);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/v1/auth/external/plex", new { enabled = true })).StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            foreach (var (index, behaviour) in behaviours.Index())
            {
                var url = "http://127.0.0.1:9";
                if (behaviour != "refuse")
                {
                    var server = await FakeHttpServer.StartAsync();
                    server.Responder = _ => Answer(behaviour, index == 0 ? "bad" : "good");
                    env.Servers.Add(server);
                    url = server.Url;
                }

                db.MediaServers.Add(new MediaServer { Name = $"Plex {index}", Url = url, Token = "server-token" });
            }

            await db.SaveChangesAsync();
            return env;
        }

        private List<FakeHttpServer> Servers => servers;

        private static FakeHttpServer.Answer Answer(string behaviour, string id)
        {
            var json = JsonSerializer.Serialize(new { MediaContainer = new { machineIdentifier = id } });
            return behaviour switch
            {
                "hang" => new(200, Stream: (_, ct) => Task.Delay(System.Threading.Timeout.Infinite, ct).ContinueWith(_ => { }, TaskScheduler.Default)),
                "slow" => new(200, Stream: async (response, ct) =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                    await response.WriteAsync(json, ct);
                }),
                "noid" => new(200, """{"MediaContainer":{}}"""),
                "nonsense" => new(200, "{}"),
                "good" => new(200, json),
                _ => new(int.Parse(behaviour, CultureInfo.InvariantCulture)),
            };
        }

        /// <summary>Makes the Plex account a user already, unless they are new.</summary>
        public async Task KnowAsync(FakePlexTvSignIn.Account account, string kind)
        {
            if (kind == "new")
            {
                return;
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            db.ExternalLogins.Add(new ExternalLogin
            {
                Provider = "plex",
                ExternalId = account.Id.ToString(CultureInfo.InvariantCulture),
                User = new User
                {
                    Username = account.Username,
                    PasswordHash = string.Empty,
                    Role = kind == "admin" ? UserRole.Admin : UserRole.User,
                    DisabledAt = kind == "disabled" ? DateTime.UtcNow : null,
                },
            });
            await db.SaveChangesAsync();
        }

        public async Task<(string Status, TimeSpan Took)> SignInAsync() => await (await StartSignInAsync(FakePlexTvSignIn.Friend))();

        /// <summary>Starts a sign-in the account approves at once; the function returned finishes it, timed.</summary>
        public async Task<Func<Task<(string Status, TimeSpan Took)>>> StartSignInAsync(FakePlexTvSignIn.Account account)
        {
            var browser = factory.CreateClientWithCookies();
            var started = await browser.PostAsJsonAsync("/api/v1/auth/external/plex/login", new { });
            var flow = await started.Content.ReadFromJsonAsync<JsonElement>();
            plexTv.Approve(plexTv.LastPinId, account);
            return async () =>
            {
                var clock = Stopwatch.StartNew();
                var response = await browser.PostAsJsonAsync("/api/v1/auth/external/poll", new { flowId = flow.GetProperty("flowId").GetString() });
                clock.Stop();
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var status = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString()!;

                // The session is open when, and only when, the answer says so.
                Assert.Equal(status == "signedIn" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
                return (status, clock.Elapsed);
            };
        }

        public async ValueTask DisposeAsync()
        {
            await factory.DisposeAsync();
            await plexTv.DisposeAsync();
            foreach (var server in servers)
            {
                await server.DisposeAsync();
            }
        }
    }

    private sealed class ShortTimeoutFactory(string plexTvUrl)
        : BigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:PlexTv:BaseUrl"] = plexTvUrl }, deleteOnDispose: true)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddHttpClient(MediaServersExtensions.HttpClientName, http => http.Timeout = Timeout));
        }
    }
}
