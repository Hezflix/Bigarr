using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Notifications;
using Bigarr.Api.Features.Notifications.Discord;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Events;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Notifications;

/// <summary>The Discord form's preview: one message per event the format posts, through the real builder, from the library when it can.</summary>
public sealed class DiscordPreviewTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Every_event_the_Discord_format_posts_has_a_preview()
    {
        var posted = DomainEventCatalog.Entries.Where(e => WebhookRouting.SentToDiscord(e.Type)).Select(e => e.Type).ToList();

        var previews = DiscordPreview.All(null, null, null, Now, null);

        Assert.Equal(posted, previews.Where(p => !p.Gathered).Select(p => p.EventType));
        Assert.All(previews, p => Assert.NotEmpty(p.Payload.Embeds!));

        var pack = Assert.Single(previews, p => p.Gathered);
        Assert.Equal(("episodeImported", DiscordMessageKind.SeasonImport), (pack.EventType, pack.Kind));
        Assert.Equal("3 Episodes Imported", pack.Payload.Embeds![0].Description);
    }

    [Fact]
    public void Every_placeholder_has_a_value_in_the_preview_even_when_the_librarys_file_lacks_it()
    {
        var film = DiscordPreview.SampleFilm(Now);
        var series = DiscordPreview.SampleSeries(Now);
        var bareFilm = film with
        {
            Movie = film.Movie with { Overview = null, Genres = null, Ratings = null },
            Version = film.Version with { Tags = null },
            File = film.File with { CustomFormats = null, CustomFormatScore = null, ReleaseGroup = null, Languages = null, MediaInfo = null },
            Release = film.Release with { Indexer = null, ReleaseGroup = null, CustomFormats = null, CustomFormatScore = null, Languages = null },
        };
        var bareSeries = series with
        {
            Series = series.Series with { Overview = null, Genres = null },
            Version = series.Version with { Tags = null },
            Episodes = [.. series.Episodes.Select(e => e with { AirDate = null })],
            File = series.File with { CustomFormats = null, CustomFormatScore = null, ReleaseGroup = null, Languages = null, MediaInfo = null },
            Release = series.Release with { Indexer = null, ReleaseGroup = null, CustomFormats = null, CustomFormatScore = null, Languages = null },
        };

        var every = new DiscordSettings(ImportFields: [.. Enum.GetValues<DiscordImportField>()]);
        var previews = DiscordPreview.All(bareFilm, bareSeries, every, Now, null);

        var empty = previews.Where(p => p.Kind is not null)
            .SelectMany(p => DiscordWebhook.Placeholders(p.Kind!.Value)
                .Where(placeholder => string.IsNullOrEmpty(p.Values?.GetValueOrDefault(placeholder.Name)))
                .Select(placeholder => $"{p.EventType}.{placeholder.Name}"))
            .ToList();
        Assert.Equal(string.Empty, string.Join(", ", empty));

        var import = previews.Single(p => p.EventType == "imported").Payload.Embeds![0];
        Assert.Equal("Sample format, Another format", import.Fields!.Single(f => f.Name == "Custom Formats").Value);
        Assert.Equal("100", import.Fields!.Single(f => f.Name == "Custom Format Score").Value);
    }

    [Fact]
    public void Every_placeholder_has_a_made_up_value_for_the_preview()
    {
        var names = Enum.GetValues<DiscordMessageKind>().SelectMany(DiscordWebhook.Placeholders).Select(p => p.Name).Distinct();

        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(DiscordPreview.Samples.GetValueOrDefault(name)), name));
    }

    [Fact]
    public void The_preview_follows_the_fields_and_the_names_of_the_settings()
    {
        static List<string> GrabFields(DiscordSettings? settings) =>
            DiscordPreview.All(null, null, settings, Now, null).Single(p => p.EventType == "grabbed").Payload.Embeds![0].Fields!.Select(f => f.Name).ToList();

        Assert.Contains("Indexer", GrabFields(null));
        Assert.DoesNotContain("Indexer", GrabFields(new DiscordSettings(GrabFields: [DiscordGrabField.Quality, DiscordGrabField.Size])));

        var named = DiscordPreview.All(null, null, new DiscordSettings(Username: "Plex night", Author: "Home"), Now, null).Single(p => p.EventType == "grabbed").Payload;
        Assert.Equal("Plex night", named.Username);
        Assert.Equal("Home", named.Embeds![0].Author!.Name);
    }

    [Fact]
    public async Task The_endpoint_previews_the_film_last_put_on_disk_and_falls_back_to_a_sample()
    {
        using var factory = new ConfiguredBigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Notifications:Enabled"] = "false" });
        var client = await ClientAsync(factory);

        var empty = await client.PostAsJsonAsync("/api/v1/notifications/discord/preview", new DiscordPreviewRequest(), Json);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        var sample = (await empty.Content.ReadFromJsonAsync<List<DiscordPreviewResponse>>(Json))!;
        Assert.Equal("Sample Film (2024)", sample.Single(p => p.EventType == "grabbed").Payload.Embeds![0].Title);

        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, Path.Combine(Path.GetTempPath(), $"bigarr-preview-{Guid.NewGuid():N}"));
        var movie = await AddMovieAsync(client, 603, hd, root.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var versionId = await db.MovieVersions.Where(v => v.MovieId == movie.Id).Select(v => v.Id).FirstAsync();
            db.MediaFiles.Add(new MediaFile
            {
                VersionId = versionId,
                RelativePath = "The Matrix (1999) [Bluray-1080p].mkv",
                OriginalReleaseTitle = "The.Matrix.1999.1080p.BluRay.x264-GROUP",
                ReleaseGroup = "GROUP",
                Size = 9_000_000_000,
                QualityId = 7,
                Languages = ["English"],
                DateAdded = Now,
            });
            await db.SaveChangesAsync();
        }

        var previews = (await client.PostAsJsonAsync("/api/v1/notifications/discord/preview", new DiscordPreviewRequest(new DiscordSettings(GrabFields: [DiscordGrabField.Release])), Json)
            .ContinueWith(t => t.Result.Content.ReadFromJsonAsync<List<DiscordPreviewResponse>>(Json)).Unwrap())!;
        var grab = previews.Single(p => p.EventType == "grabbed").Payload.Embeds![0];
        Assert.Equal($"{movie.Title} ({movie.Year})", grab.Title);
        var release = Assert.Single(grab.Fields!);
        Assert.Contains("The.Matrix.1999.1080p.BluRay.x264-GROUP", release.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_preview_renders_the_forms_unsaved_template_and_the_editor_gets_defaults_placeholders_and_presets()
    {
        using var factory = new ConfiguredBigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Notifications:Enabled"] = "false" });
        var client = await ClientAsync(factory);
        var template = new DiscordTemplate(DiscordMessageKind.MovieGrab, "{title} in {quality}", "Grabbed from {indexer}", null, 0x00FF00, DiscordImageSlot.None, DiscordImageSlot.None,
            [new("Size", "{size}", true), new("Nothing", "{customFormats}"), new("Group", "{group}", true)]);
        var settings = new DiscordSettings(Templates: [template]);

        var response = await client.PostAsJsonAsync("/api/v1/notifications/discord/preview", new DiscordPreviewRequest(settings), Json);
        var previews = (await response.Content.ReadFromJsonAsync<List<DiscordPreviewResponse>>(Json))!;

        var grab = previews.Single(p => p.EventType == "grabbed");
        var embed = grab.Payload.Embeds![0];
        Assert.Equal(DiscordMessageKind.MovieGrab, grab.Kind);
        Assert.Equal("Sample Film in Bluray-1080p", embed.Title);
        Assert.Equal("Grabbed from Example indexer", embed.Description);
        Assert.Equal(0x00FF00, embed.Color);
        Assert.Equal(new[] { "Size", "Nothing", "Group" }, embed.Fields!.Select(f => f.Name));
        Assert.Equal(DiscordPreview.Samples["customFormats"], embed.Fields![1].Value);
        Assert.Equal(new[] { 0, 1, 2 }, grab.FieldSources);
        Assert.Equal("Bluray-1080p", grab.Values!["quality"]);
        Assert.Null(previews.Single(p => p.EventType == "test").Kind);
        Assert.Equal("Movie Imported", previews.Single(p => p.EventType == "imported").Payload.Embeds![0].Description);

        var kinds = (await (await client.PostAsJsonAsync("/api/v1/notifications/discord/templates", new DiscordPreviewRequest(new DiscordSettings(GrabFields: [DiscordGrabField.Quality])), Json))
            .Content.ReadFromJsonAsync<List<DiscordTemplateKindResponse>>(Json))!;
        Assert.Equal(Enum.GetValues<DiscordMessageKind>(), kinds.Select(k => k.Kind));
        var movieGrab = kinds.Single(k => k.Kind == DiscordMessageKind.MovieGrab);
        Assert.Equal(new[] { "Quality" }, movieGrab.Default.Fields!.Select(f => f.Name));
        Assert.Contains(movieGrab.Placeholders, p => p.Name == "indexer");
        Assert.DoesNotContain(movieGrab.Placeholders, p => p.Name == "episode");
        Assert.Contains(kinds.Single(k => k.Kind == DiscordMessageKind.EpisodeGrab).Placeholders, p => p.Name == "episode");
        Assert.Equal(new[] { "standard", "compact", "rich" }, movieGrab.Presets.Select(p => p.Name));
    }

    [Fact]
    public async Task An_endpoint_keeps_its_templates_and_refuses_broken_ones()
    {
        using var factory = new ConfiguredBigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Notifications:Enabled"] = "false" });
        var client = await ClientAsync(factory);
        const string url = "https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz";
        var template = new DiscordTemplate(DiscordMessageKind.EpisodeImport, "{series} {season:00}x{episode:00}", null, "{author}", null, DiscordImageSlot.Fanart, DiscordImageSlot.None, [new("Quality", "{quality}", true)]);

        var created = await client.PostAsJsonAsync("/api/v1/notifications", new NotificationEndpointRequest("Discord", url, Format: WebhookFormat.Discord, Discord: new DiscordSettings(Templates: [template])), Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<NotificationEndpointResponse>(Json))!;
        Assert.Equivalent(template, Assert.Single(saved.Discord!.Templates!));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.Equivalent(template, Assert.Single((await db.NotificationEndpoints.AsNoTracking().SingleAsync(e => e.Id == saved.Id)).Discord!.Templates!));
        }

        foreach (var broken in new[]
        {
            template with { Fields = [.. Enumerable.Range(0, 26).Select(i => new DiscordTemplateField($"F{i}", "{quality}"))] },
            template with { Color = -1 },
            template with { Title = new string('t', 300) },
        })
        {
            var refused = await client.PostAsJsonAsync("/api/v1/notifications", new NotificationEndpointRequest("Broken", url, Format: WebhookFormat.Discord, Discord: new DiscordSettings(Templates: [broken])), Json);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("Invalid Discord template", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var unknownKind = await client.PostAsync("/api/v1/notifications", new StringContent(
            $$$"""{"name":"Ghost","url":"{{{url}}}","format":"discord","discord":{"templates":[{"kind":"weatherReport","title":"x"}]}}""", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, unknownKind.StatusCode);
    }
}
