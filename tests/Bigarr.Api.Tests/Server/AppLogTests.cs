using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Server.Logs;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Logging;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Metadata;
using Microsoft.Extensions.Options;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Server;

/// <summary>The app log lands in daily files under the config folder; a task's runs read back what they logged.</summary>
public sealed class AppLogTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    [Fact]
    public async Task A_task_run_is_logged_under_its_task_and_read_back_by_run()
    {
        var client = await ClientAsync(factory);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/system/tasks/{RssSyncJob.JobName}/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/system/tasks/{RssSyncJob.JobName}/run", null)).StatusCode);

        var runs = (await client.GetFromJsonAsync<List<TaskRunLogResponse>>($"/api/v1/system/tasks/{RssSyncJob.JobName}/logs", Json))!;
        Assert.True(runs.Count >= 2);
        Assert.NotEqual(runs[0].RunId, runs[1].RunId);
        Assert.True(runs[0].StartedAt >= runs[1].StartedAt, "newest run first");
        Assert.All(runs, run => Assert.All(run.Entries, e => Assert.Equal(run.RunId, e.RunId)));
        Assert.Contains(runs[0].Entries, e => e.Message.Contains($"Task {RssSyncJob.JobName} done", StringComparison.Ordinal));

        // The whole log has them too, filtered by task; what ran outside a task carries none.
        var page = (await client.GetFromJsonAsync<LogPageResponse>($"/api/v1/system/logs?task={RssSyncJob.JobName}", Json))!;
        Assert.NotEmpty(page.Entries);
        Assert.All(page.Entries, e => Assert.Equal(RssSyncJob.JobName, e.Task));

        var files = (await client.GetFromJsonAsync<List<AppLogFile>>("/api/v1/system/logs/files", Json))!;
        var today = files[0];
        var text = await client.GetStringAsync($"/api/v1/system/logs/files/{today.Name}");
        Assert.Contains($"[INF] ({RssSyncJob.JobName} ", text, StringComparison.Ordinal);

        // The level as the generated client sends it (camelCase), and as a person types it.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/system/logs?level=information")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/system/logs?level=Warning")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/system/logs?level=loud")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/system/logs/files/..%2Fbigarr.db")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/system/tasks/nope/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateAnonymousClient().GetAsync("/api/v1/system/logs")).StatusCode);
    }

    [Fact]
    public void The_store_filters_pages_back_and_prunes_old_days()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-logs-{Guid.NewGuid():N}");
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        try
        {
            using (var store = new AppLogStore(Options.Create(new BigarrOptions { ConfigDirectory = directory }), time))
            {
                store.Write(Entry(store.Now, AppLogLevel.Information, "first day"));
                time.Advance(TimeSpan.FromDays(3));
                store.Write(Entry(store.Now, AppLogLevel.Warning, "disk almost full"));
                time.Advance(TimeSpan.FromMinutes(1));
                store.Write(Entry(store.Now, AppLogLevel.Debug, "noise"));
                time.Advance(TimeSpan.FromMinutes(1));
                store.Write(Entry(store.Now, AppLogLevel.Error, "import failed", task: "RssSync"));

                Assert.Equal(["import failed", "disk almost full", "first day"], store.Query(new AppLogQuery()).Entries.Select(e => e.Message));
                Assert.Equal(["import failed", "disk almost full"], store.Query(new AppLogQuery(AppLogLevel.Warning)).Entries.Select(e => e.Message));
                Assert.Equal(["disk almost full"], store.Query(new AppLogQuery(Search: "DISK")).Entries.Select(e => e.Message));
                Assert.Equal(["import failed"], store.Query(new AppLogQuery(Task: "RssSync")).Entries.Select(e => e.Message));

                // Paging back: a page of one says there is more, the next page starts before its last entry.
                var (first, more) = store.Query(new AppLogQuery(Limit: 1));
                Assert.True(more);
                var (second, _) = store.Query(new AppLogQuery(Before: first[^1].Time, Limit: 5));
                Assert.Equal(["disk almost full", "first day"], second.Select(e => e.Message));

                // A line cut by a crash is skipped, not fatal.
                File.AppendAllText(Path.Combine(store.Directory, store.Files()[0].Name), "{\"time\":\"2026-12-04T10:0\n");
                Assert.Equal(3, store.Query(new AppLogQuery()).Entries.Count);

                // A week later the first day's file goes when the new day's file opens.
                time.Advance(TimeSpan.FromDays(AppLogStore.RetentionDays));
                store.Write(Entry(store.Now, AppLogLevel.Information, "a week later"));
                Assert.DoesNotContain(store.Files(), f => f.Date == new DateOnly(2026, 12, 1));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_day_keeps_its_latest_lines_within_its_size_cap()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-logs-cap-{Guid.NewGuid():N}");
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        try
        {
            using var store = new AppLogStore(Options.Create(new BigarrOptions { ConfigDirectory = directory }), time) { MaxBytesPerDay = 20_000 };
            for (var i = 0; i < 500; i++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                store.Write(Entry(store.Now, AppLogLevel.Information, $"line {i:D3} {new string('x', 100)}"));
            }

            // Two files for the day at most, the current one first, together under the cap.
            var files = store.Files();
            Assert.Equal(["bigarr-2026-12-01.log", "bigarr-2026-12-01.1.log"], files.Select(f => f.Name));
            Assert.True(files.Sum(f => f.Size) <= 20_000 + 400, $"{files.Sum(f => f.Size)} bytes kept");

            // The newest lines are kept, newest first across both files, and the oldest are gone.
            var entries = store.Query(new AppLogQuery(Limit: AppLogStore.MaxLimit)).Entries;
            Assert.StartsWith("line 499", entries[0].Message, StringComparison.Ordinal);
            Assert.Equal(entries.OrderByDescending(e => e.Time).Select(e => e.Message), entries.Select(e => e.Message));
            Assert.DoesNotContain(entries, e => e.Message.StartsWith("line 000", StringComparison.Ordinal));
            Assert.NotNull(store.PathOf("bigarr-2026-12-01.1.log"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Lines of every length up to past a read block, in every shape a file can have: what a plain forward read finds.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_query_finds_what_a_plain_read_of_the_file_finds(string newLine)
    {
        InStore((store, _) =>
        {
            var random = new Random(7);
            var time = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            var text = new StringBuilder();
            for (var i = 0; i < 1500; i++)
            {
                var level = (AppLogLevel)random.Next(6);
                var task = random.Next(4) switch { 0 => "RssSync", 1 => "Sync \"é\" <a>", _ => null };
                var length = random.Next(300) == 0 ? AppLogStore.BlockSize * random.Next(1, 4) : random.Next(400);
                var line = JsonSerializer.Serialize(
                    new { time = time.AddSeconds(i), level, category = "Tests", message = $"{i} {new string('é', length)}", task, runId = task is null ? null : $"run{i / 100}" },
                    Unescaped);
                text.Append(random.Next(50) == 0 ? line[..(line.Length / 2)] : line).Append(newLine);
                if (random.Next(50) == 0)
                {
                    text.Append(newLine);
                }
            }

            text.Append("{\"time\":\"2026-12-01T"); // being written, or cut by a crash
            WriteFile(store, text.ToString());
            var all = text.ToString().Split(newLine).Select(Read).OfType<AppLogEntry>().Reverse().ToList();
            Assert.True(all.Count > AppLogStore.MaxLimit);

            void Same(AppLogQuery query, Func<AppLogEntry, bool> matches)
            {
                var expected = all.Where(matches).ToList();
                var (entries, more) = store.Query(query);
                Assert.Equal(expected.Take(query.Limit), entries);
                Assert.Equal(expected.Count > query.Limit, more);
            }

            foreach (var level in Enum.GetValues<AppLogLevel>())
            {
                Same(new AppLogQuery(level, Limit: AppLogStore.MaxLimit), e => e.Level >= level);
            }

            Same(new AppLogQuery(AppLogLevel.Trace, Task: "RssSync", Limit: 1000), e => e.Task == "RssSync");
            Same(new AppLogQuery(AppLogLevel.Trace, RunId: "run7", Limit: 10), e => e.RunId == "run7");
            Same(new AppLogQuery(AppLogLevel.Trace, Search: "É", Limit: 1000), e => e.Message.Contains('é', StringComparison.Ordinal));
            Same(new AppLogQuery(AppLogLevel.Error, Search: "nowhere"), _ => false);

            // Every page through the before cursor, down to the first line.
            var paged = new List<AppLogEntry>();
            for (var (page, more) = (new List<AppLogEntry>(), true); more; paged.AddRange(page))
            {
                (page, more) = store.Query(new AppLogQuery(AppLogLevel.Trace, Before: paged.Count == 0 ? null : paged[^1].Time, Limit: 97));
            }

            Assert.Equal(all, paged);
        });
    }

    [Fact]
    public void A_character_split_between_two_blocks_is_read_whole()
    {
        InStore((store, _) =>
        {
            // One more byte after the characters each time: the block starts on each byte of a four-byte character.
            for (var tail = 0; tail < 4; tail++)
            {
                var message = string.Concat(Enumerable.Repeat("😀", AppLogStore.BlockSize / 3)) + new string('x', tail);
                WriteFile(store, $"{{\"time\":\"2026-12-01T10:00:00Z\",\"level\":\"information\",\"category\":\"Tests\",\"message\":\"{message}\"}}\n");
                Assert.Equal(message, Assert.Single(store.Query(new AppLogQuery()).Entries).Message);
            }
        });
    }

    [Fact]
    public void Damaged_text_shows_with_replacement_characters_and_an_empty_file_has_nothing()
    {
        InStore((store, _) =>
        {
            WriteFile(store, string.Empty);
            Assert.Empty(store.Query(new AppLogQuery()).Entries);
            WriteFile(store, "\n\r\n\n");
            Assert.Empty(store.Query(new AppLogQuery()).Entries);

            byte[] line = [.. "{\"time\":\"2026-12-01T10:00:00Z\",\"level\":\"error\",\"category\":\"Tests\",\"message\":\"a"u8, 0xC3, .. "b\"}\n"u8];
            File.WriteAllBytes(Path.Combine(store.Directory, Today), line);
            Assert.Equal("a\uFFFDb", Assert.Single(store.Query(new AppLogQuery(AppLogLevel.Error)).Entries).Message);
        });
    }

    [Fact]
    public void What_a_message_says_never_passes_for_a_level_or_a_task_and_escaped_task_names_are_found()
    {
        InStore((store, time) =>
        {
            const string Odd = "Sync \"é\" <b> \\ + 😀";
            store.Write(Entry(store.Now, AppLogLevel.Information, "\"level\":\"error\",\"task\":\"RssSync\""));
            time.Advance(TimeSpan.FromSeconds(1));
            store.Write(Entry(store.Now, AppLogLevel.Warning, "odd name", task: Odd));

            // The same words unescaped in the line, inside an unknown object: kept by the byte check, then refused.
            File.AppendAllText(
                Path.Combine(store.Directory, Today),
                "{\"time\":\"2026-12-01T10:00:02Z\",\"level\":\"information\",\"category\":\"Tests\",\"message\":\"nested\",\"x\":{\"level\":\"error\",\"task\":\"RssSync\"}}\n");

            Assert.Empty(store.Query(new AppLogQuery(AppLogLevel.Error)).Entries);
            Assert.Empty(store.Query(new AppLogQuery(Task: "RssSync")).Entries);
            Assert.Equal("odd name", Assert.Single(store.Query(new AppLogQuery(Task: Odd)).Entries).Message);
            Assert.Equal("odd name", Assert.Single(store.Query(new AppLogQuery(AppLogLevel.Warning, RunId: "run1")).Entries).Message);
            Assert.Equal(3, store.Query(new AppLogQuery()).Entries.Count);
        });
    }

    [Fact]
    public void A_read_goes_on_through_a_file_appended_to_rolled_over_and_pruned_meanwhile()
    {
        InStore((store, time) =>
        {
            void Write(int from, int to)
            {
                for (var i = from; i < to; i++)
                {
                    time.Advance(TimeSpan.FromSeconds(1));
                    store.Write(Entry(store.Now, AppLogLevel.Information, $"{i} {new string('x', 1000)}"));
                }
            }

            Write(0, 300);
            var path = Path.Combine(store.Directory, Today);
            using var read = AppLogStore.ReadNewestFirst(path, new AppLogStore.LineFilter(new AppLogQuery()), CancellationToken.None).GetEnumerator();
            Assert.True(read.MoveNext());
            var numbers = new List<string> { read.Current.Message.Split(' ')[0] };

            Write(300, 700);
            Assert.Contains(store.Files(), f => f.Name == "bigarr-2026-12-01.1.log");
            File.Delete(Path.Combine(store.Directory, "bigarr-2026-12-01.1.log"));
            while (read.MoveNext())
            {
                numbers.Add(read.Current.Message.Split(' ')[0]);
            }

            Assert.Equal(Enumerable.Range(0, 300).Reverse().Select(i => $"{i}"), numbers);
            Assert.Empty(AppLogStore.ReadNewestFirst(path + ".gone", new AppLogStore.LineFilter(new AppLogQuery()), CancellationToken.None));
        }, maxBytesPerDay: 1_000_000);
    }

    [Fact]
    public void A_file_emptied_during_a_read_ends_it()
    {
        InStore((store, _) =>
        {
            for (var i = 0; i < 300; i++)
            {
                store.Write(Entry(store.Now, AppLogLevel.Information, new string('x', 1000)));
            }

            var path = Path.Combine(store.Directory, Today);
            using var read = AppLogStore.ReadNewestFirst(path, new AppLogStore.LineFilter(new AppLogQuery()), CancellationToken.None).GetEnumerator();
            Assert.True(read.MoveNext());
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                file.SetLength(0);
            }

            var rest = 0;
            while (read.MoveNext())
            {
                rest++;
            }

            Assert.InRange(rest, 1, 100); // what the first block held
        });
    }

    [Fact]
    public void A_cancelled_request_stops_the_read()
    {
        InStore((store, _) =>
        {
            for (var i = 0; i < 300; i++)
            {
                store.Write(Entry(store.Now, AppLogLevel.Information, new string('x', 1000)));
            }

            using var cancelled = new CancellationTokenSource();
            using var read = AppLogStore.ReadNewestFirst(Path.Combine(store.Directory, Today), new AppLogStore.LineFilter(new AppLogQuery()), cancelled.Token).GetEnumerator();
            Assert.True(read.MoveNext());
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
            {
                while (read.MoveNext())
                {
                }
            });
            Assert.Throws<OperationCanceledException>(() => store.Query(new AppLogQuery(Search: "nowhere"), cancelled.Token));
        });
    }

    private const string Today = "bigarr-2026-12-01.log";

    private static readonly JsonSerializerOptions Unescaped = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static AppLogEntry? Read(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<AppLogEntry>(line, Unescaped);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteFile(AppLogStore store, string text)
    {
        Directory.CreateDirectory(store.Directory);
        File.WriteAllText(Path.Combine(store.Directory, Today), text);
    }

    private static void InStore(Action<AppLogStore, MutableTimeProvider> test, long maxBytesPerDay = AppLogStore.DefaultMaxBytesPerDay)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-logs-read-{Guid.NewGuid():N}");
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        try
        {
            using var store = new AppLogStore(Options.Create(new BigarrOptions { ConfigDirectory = directory }), time) { MaxBytesPerDay = maxBytesPerDay };
            test(store, time);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static AppLogEntry Entry(DateTime time, AppLogLevel level, string message, string? task = null) =>
        new(time, level, "Tests", message, null, task, task is null ? null : "run1");
}
