using Bigarr.Api.Features.Notifications.Discord;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Events;
using Bigarr.Domain.Issues;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Bigarr.Domain.Requests;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Tests.Notifications;

/// <summary>
/// Discord message templates: a kind's default template renders today's message exactly, whatever the field choices;
/// placeholders, formats, unknown tokens and empty fields; Discord's limits; the presets.
/// </summary>
public sealed class DiscordTemplateTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 10, 0, 0, DateTimeKind.Utc);
    private const string Folder = "/movies/The Matrix (1999)";

    private static readonly MovieRef Movie = new(
        7,
        603,
        "tt0133093",
        "The Matrix",
        1999,
        "A hacker learns the truth about his reality.",
        ["Action", "Science Fiction"],
        [new ImageRef(ImageType.Poster, "https://image.tmdb.org/t/p/original/poster.jpg"), new ImageRef(ImageType.Fanart, "https://image.tmdb.org/t/p/original/fanart.jpg")],
        null,
        null,
        null,
        "en",
        new RatingsRef(new RatingValue(8.218, 26000), null));

    private static readonly VersionRef Version = new(42, "4k", VersionMode.Managed, false, true, "4K", Folder, [new TagRef(3, "kids"), new TagRef(1, "alice")], Path.Combine(Folder, "m.mkv"), 25_000_000_000);

    private static readonly ReleaseRef Release = new(
        "The.Matrix.1999.2160p.UHD.BluRay.x265-GROUP", "Bluray-2160p", "Mock", 25_000_000_000, "GROUP", 50, null, 1, ["English"], IndexerFlags.Freeleech, ["x265 (HD)", "UHD Bluray"], [5, 7], 1500);

    private static readonly FileRef File = new(
        77, Path.Combine(Folder, "m.mkv"), "Bluray-2160p", 25_000_000_000, ["x265 (HD)"], 100, "m.mkv", 1, "GROUP", Release.Title, ["English"], IndexerFlags.Freeleech,
        new MediaInfoRef(5.1, "EAC3", ["eng", "eng"], 3840, 2160, ["eng", "fre"], "x265", "HDR", "HDR10"), Now, [5]);

    private static readonly SeriesRef Show = new(
        3, 81189, 1396, "tt0903747", "Breaking Bad", 2008, SeriesType.Standard, "A chemistry teacher turns to crime.", ["Drama", "Crime"],
        [new ImageRef(ImageType.Poster, "https://image.tmdb.org/t/p/original/show-poster.jpg"), new ImageRef(ImageType.Fanart, "https://image.tmdb.org/t/p/original/show-fanart.jpg")]);

    private static readonly SeriesVersionRef ShowVersion = new(12, "1080p", true, true, "Series 1080p", "/tv/Breaking Bad (2008)", [new TagRef(1, "alice")]);

    private static readonly List<EpisodeRef> Episodes = [new(201, 2, 5, "Breakage", AirDate: new DateOnly(2009, 4, 5), Overview: "Walt and Jesse expand."), new(202, 2, 6, "Peekaboo")];

    private static readonly ReleaseRef EpisodeRelease = new("Breaking.Bad.S02E05E06.1080p.BluRay.x264-DEMAND", "Bluray-1080p", "Mock", 4_000_000_000, "DEMAND", CustomFormats: ["HD"], CustomFormatScore: 20);

    private static readonly FileRef EpisodeFile = new(
        900, "/tv/Breaking Bad (2008)/Season 02/S02E05E06.mkv", "Bluray-1080p", 4_000_000_000, ReleaseGroup: "DEMAND", SceneName: EpisodeRelease.Title,
        MediaInfo: new MediaInfoRef(2, "AAC", ["eng"], 1920, 1080, ["eng"], "h264", null, null), CustomFormats: ["HD"], CustomFormatScore: 20);

    private static readonly DiscordContext Context = new("https://bigarr.example.org", ["100000000000000001"]);

    /// <summary>Field choices from Radarr's defaults to every field and none, and a few in between.</summary>
    public static TheoryData<string> Settings => new() { "default", "all", "none", "some", "images-only", "author" };

    private static DiscordSettings SettingsOf(string name) => name switch
    {
        "default" => new DiscordSettings(),
        "all" => new DiscordSettings(GrabFields: [.. Enum.GetValues<DiscordGrabField>()], ImportFields: [.. Enum.GetValues<DiscordImportField>()], ManualInteractionFields: [.. Enum.GetValues<DiscordManualInteractionField>()]),
        "none" => new DiscordSettings(GrabFields: [], ImportFields: [], ManualInteractionFields: []),
        "some" => new DiscordSettings(
            GrabFields: [DiscordGrabField.Quality, DiscordGrabField.Release, DiscordGrabField.Fanart, DiscordGrabField.CustomFormatScore],
            ImportFields: [DiscordImportField.Codecs, DiscordImportField.Languages, DiscordImportField.Poster, DiscordImportField.Tags],
            ManualInteractionFields: [DiscordManualInteractionField.DownloadTitle, DiscordManualInteractionField.Genres, DiscordManualInteractionField.Group]),
        "images-only" => new DiscordSettings(GrabFields: [DiscordGrabField.Poster, DiscordGrabField.Fanart], ImportFields: [DiscordImportField.Fanart], ManualInteractionFields: [DiscordManualInteractionField.Poster]),
        _ => new DiscordSettings(Username: "Plex night", Avatar: "https://example.org/a.png", Author: "Home"),
    };

    /// <summary>Every event a template can rewrite, several ways: with and without a film, a daily show, a long overview, Seerr's messages.</summary>
    private static List<DomainEvent> Events()
    {
        var film = new PreviewFilm(Movie, Version, File, Release);
        var series = new PreviewSeries(Show, ShowVersion, Episodes, EpisodeFile, EpisodeRelease);
        var daily = series with { Series = Show with { Type = SeriesType.Daily, TvdbId = null, ImdbId = null, Images = null }, Episodes = [Episodes[0]] };
        var bare = new PreviewFilm(Movie with { ImdbId = null, Year = null, Images = null, Ratings = null, Genres = null, Overview = new string('x', 900) }, Version with { Tags = null }, File with { MediaInfo = null, SceneName = null }, Release with { Size = 0, Indexer = null, CustomFormats = null });
        var events = new List<DomainEvent>();
        foreach (var type in DomainEventCatalog.Entries.Select(e => e.Type))
        {
            events.AddRange(new[] { DiscordPreview.Event(type, film, series, Now), DiscordPreview.Event(type, bare, daily, Now) }.OfType<DomainEvent>());
        }

        var seriesRequest = new RequestRef(9, RequestMediaType.Series, null, 81189, "Breaking Bad", 2008, null, true, [2, 1], "demo-viewer", 2);
        var episodeIssue = new IssueRef(4, IssueType.Subtitles, IssueScope.Episode, IssueStatus.Open, RequestMediaType.Series, 1396, 81189, "Breaking Bad", 2008, "https://image.tmdb.org/t/p/w500/s.jpg",
            2, "S02E05 · Breakage", "1080p", "The subtitles are late.", "demo-viewer", 2);
        events.AddRange(
        [
            new DownloadFailed(null, null, Release, 1, "Stalled", false, false) { OccurredAt = Now },
            new ImportFailed(null, null, Release, 1, "No video file") { OccurredAt = Now },
            new MovieDeleted(Movie, true) { OccurredAt = Now },
            new SeriesDeleted(Show, true) { OccurredAt = Now },
            new EpisodeFileImported(Show, ShowVersion, Episodes, EpisodeFile, null, EpisodeRelease, 2, true, "hardlink") { OccurredAt = Now },
            new RequestCreated(seriesRequest, false) { OccurredAt = Now },
            new RequestApproved(seriesRequest, "admin", true) { OccurredAt = Now },
            new RequestDeclined(seriesRequest, "admin", null) { OccurredAt = Now },
            new IssueCreated(episodeIssue) { OccurredAt = Now },
            new IssueCommented(episodeIssue, 1, "Same here.", "demo-admin", 1) { OccurredAt = Now },
        ]);
        return events;
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void A_default_template_renders_todays_message_exactly(string name)
    {
        var settings = SettingsOf(name);
        var checkedKinds = new HashSet<DiscordMessageKind>();
        foreach (var domainEvent in Events())
        {
            var kind = DiscordWebhook.KindOf(domainEvent);
            if (kind is null)
            {
                continue;
            }

            checkedKinds.Add(kind.Value);
            var today = DiscordWebhook.Serialize(DiscordWebhook.Payload(domainEvent, settings, Context)!);
            var templated = settings with { Templates = [DiscordWebhook.DefaultTemplate(kind.Value, settings)] };
            Assert.Equal(today, DiscordWebhook.Serialize(DiscordWebhook.Payload(domainEvent, templated, Context)!));
        }

        foreach (var pack in new[] { SeasonPack(Show, 3, upgrades: 0), SeasonPack(Show, 30, upgrades: 2), SeasonPack(Show with { Type = SeriesType.Daily }, 4, upgrades: 4) })
        {
            checkedKinds.Add(DiscordMessageKind.SeasonImport);
            var today = DiscordWebhook.Serialize(DiscordWebhook.Payload(pack, settings, Context)!);
            var templated = settings with { Templates = [DiscordWebhook.DefaultTemplate(DiscordMessageKind.SeasonImport, settings)] };
            Assert.Equal(today, DiscordWebhook.Serialize(DiscordWebhook.Payload(pack, templated, Context)!));
        }

        Assert.Equal(Enum.GetValues<DiscordMessageKind>().Order(), checkedKinds.Order());
    }

    [Fact]
    public void Each_kind_fills_exactly_the_placeholders_it_offers()
    {
        foreach (var domainEvent in Events())
        {
            if (DiscordWebhook.TemplateValues(domainEvent, null, Context) is { } values)
            {
                Assert.Equal(DiscordWebhook.Placeholders(values.Kind).Select(p => p.Name).Order(), values.Values.Keys.Order());
            }
        }

        var season = DiscordWebhook.SeasonValues(null, SeasonPack(Show, 3, 0));
        Assert.Equal(DiscordWebhook.Placeholders(DiscordMessageKind.SeasonImport).Select(p => p.Name).Order(), season.Values.Keys.Order());
        Assert.All(Enum.GetValues<DiscordMessageKind>(), k => Assert.All(DiscordWebhook.Placeholders(k), p => Assert.False(string.IsNullOrWhiteSpace(p.Description))));
    }

    [Fact]
    public void Placeholders_are_replaced_formatted_or_left_alone()
    {
        var template = new DiscordTemplate(
            DiscordMessageKind.EpisodeImport,
            "{series} S{season:00}E{episode:00} · {episodeTitle}",
            "{quality} {nope} {title:00} {episode:Q} {{size}}",
            "On {author}",
            0x123456,
            DiscordImageSlot.Fanart,
            DiscordImageSlot.Poster,
            [new("Episodes", "{episodeCount} ({episodes})", true)]);

        var embed = Rendered(template, new DiscordSettings(Author: "Home"));

        Assert.Equal("Breaking Bad S02E05 · Breakage + Peekaboo", embed.Title);
        Assert.Equal("Bluray-1080p {nope} Breaking Bad 5 {3.7 GB}", embed.Description);
        Assert.Equal("On Home", embed.Author!.Name);
        Assert.Equal(0x123456, embed.Color);
        Assert.Equal("https://image.tmdb.org/t/p/original/show-fanart.jpg", embed.Thumbnail!.Url);
        Assert.Equal("https://image.tmdb.org/t/p/original/show-poster.jpg", embed.Image!.Url);
        Assert.Equal(new DiscordField("Episodes", "2 (2x05x06)", true), Assert.Single(embed.Fields!));
        Assert.Equal("http://thetvdb.com/?tab=series&id=81189", embed.Url);
    }

    [Fact]
    public void A_field_whose_placeholders_are_all_empty_goes_and_an_empty_part_is_left_out()
    {
        var template = new DiscordTemplate(
            DiscordMessageKind.EpisodeImport,
            "{languagesX}",
            "{group}",
            "  ",
            null,
            DiscordImageSlot.None,
            DiscordImageSlot.None,
            [
                new("Group", "`{group}`"),
                new("Both", "{quality} / {group}"),
                new("Fixed", "no placeholder"),
                new("{nothing}", "{quality}"),
                new("{customFormats}", "{quality}"),
            ]);
        var file = EpisodeFile with { ReleaseGroup = null, CustomFormats = null };

        var embed = DiscordWebhook.Payload(Imported(file), new DiscordSettings(Templates: [template]))!.Embeds![0];
        var rendered = DiscordWebhook.Render(template, DiscordWebhook.TemplateValues(Imported(file), null, null)!);

        Assert.Equal("{languagesX}", embed.Title);
        Assert.Null(embed.Description);
        Assert.Null(embed.Author);
        Assert.Null(embed.Thumbnail);
        Assert.Equal((int)DiscordColor.Success, embed.Color);
        Assert.Equal(new[] { "Both", "Fixed", "{nothing}" }, embed.Fields!.Select(f => f.Name));
        Assert.Equal("Bluray-1080p / ", embed.Fields![0].Value);
        Assert.Equal(new[] { 1, 2, 3 }, rendered.FieldSources);
    }

    [Fact]
    public void A_blank_box_keeps_its_place_so_the_next_inline_field_starts_a_new_line()
    {
        var template = new DiscordTemplate(
            DiscordMessageKind.EpisodeImport,
            "{subject}",
            Fields:
            [
                new("Group", "{group}", true),
                new("Size", "{size}", true),
                new(string.Empty, string.Empty, true),
                new("Languages", "{quality}", true),
            ]);

        var rendered = DiscordWebhook.Render(template, DiscordWebhook.TemplateValues(Imported(EpisodeFile), null, null)!);
        var blank = rendered.Embed.Fields![2];

        Assert.Equal(new[] { "Group", "Size", DiscordWebhook.BlankText, "Languages" }, rendered.Embed.Fields!.Select(f => f.Name));
        Assert.Equal(DiscordWebhook.BlankText, blank.Value);
        Assert.True(blank.Inline);
        Assert.Equal(new[] { 0, 1, 2, 3 }, rendered.FieldSources);
        Assert.Null(DiscordWebhook.TemplateError([template]));
    }

    [Fact]
    public void A_rendered_template_is_cut_to_Discords_limits()
    {
        var fields = Enumerable.Range(0, 30).Select(i => new DiscordTemplateField($"F{i}", new string('v', 1000) + "{quality}")).ToList();
        var template = new DiscordTemplate(DiscordMessageKind.EpisodeImport, new string('t', 250) + "{series}", "{overview}", null, null, DiscordImageSlot.None, DiscordImageSlot.None, fields);

        var payload = DiscordWebhook.Payload(Imported(EpisodeFile), new DiscordSettings(Templates: [template]))!;
        var embed = payload.Embeds![0];

        Assert.Equal(DiscordWebhook.TitleLimit, embed.Title!.Length);
        Assert.EndsWith("...", embed.Title);
        Assert.True(embed.Fields!.Count <= DiscordWebhook.FieldCountLimit);
        Assert.All(embed.Fields, f => Assert.True(f.Value.Length <= DiscordWebhook.FieldValueLimit));
        Assert.True(DiscordWebhook.Length(embed) <= DiscordWebhook.TotalLimit);
    }

    [Fact]
    public void A_template_only_changes_its_own_kind_and_keeps_Seerrs_mentions()
    {
        var settings = new DiscordSettings(Templates: [new DiscordTemplate(DiscordMessageKind.Request, "{title} wanted by {requestedBy}", null, "{event}", null, DiscordImageSlot.None, DiscordImageSlot.None, [])]);
        var request = new RequestRef(7, RequestMediaType.Movie, 603, null, "The Matrix", 1999, null, false, [], "demo-viewer", 2);
        var grab = new ReleaseGrabbed(Movie, Version, Release, 1, "qBittorrent", "x", "rss") { OccurredAt = Now };

        var payload = DiscordWebhook.Payload(new RequestCreated(request, false) { OccurredAt = Now }, settings, Context)!;

        Assert.Equal("The Matrix wanted by demo-viewer", payload.Embeds![0].Title);
        Assert.Equal("New Movie Request", payload.Embeds[0].Author!.Name);
        Assert.Equal("https://bigarr.example.org", payload.Embeds[0].Author!.Url);
        Assert.Equal("https://bigarr.example.org/discover/movie/603", payload.Embeds[0].Url);
        Assert.Equal("<@100000000000000001>", payload.Content);
        Assert.Equal(new[] { "100000000000000001" }, payload.AllowedMentions!.Users);
        Assert.Equal(DiscordWebhook.Serialize(DiscordWebhook.Payload(grab, null)!), DiscordWebhook.Serialize(DiscordWebhook.Payload(grab, settings)!));
    }

    [Fact]
    public void A_season_pack_follows_its_own_template_not_the_episode_import()
    {
        var settings = new DiscordSettings(Templates:
        [
            new DiscordTemplate(DiscordMessageKind.SeasonImport, "{series} season {season}", "{episodeCount} episodes", null, null, DiscordImageSlot.None, DiscordImageSlot.None, [new("Size", "{size}")]),
            new DiscordTemplate(DiscordMessageKind.EpisodeImport, "single", null, null, null, DiscordImageSlot.None, DiscordImageSlot.None, []),
        ]);

        var embed = DiscordWebhook.Payload(SeasonPack(Show, 3, 0), settings)!.Embeds![0];

        Assert.Equal("Breaking Bad season 1", embed.Title);
        Assert.Equal("3 episodes", embed.Description);
        Assert.Equal("5.6 GB", embed.Fields![0].Value);
        Assert.Equal("single", DiscordWebhook.Payload(SeasonPack(Show, 1, 0), settings)!.Embeds![0].Title);
    }

    [Fact]
    public void The_presets_start_from_todays_message_and_fit_the_template_rules()
    {
        foreach (var kind in Enum.GetValues<DiscordMessageKind>())
        {
            var presets = DiscordWebhook.Presets(kind, null);

            Assert.Equal(new[] { "standard", "compact", "rich" }, presets.Select(p => p.Name));
            Assert.Equivalent(DiscordWebhook.DefaultTemplate(kind, null), presets[0].Template, strict: true);
            Assert.True(presets[1].Template.Fields!.Count <= presets[2].Template.Fields!.Count);
            Assert.All(presets, p => Assert.Null(DiscordWebhook.TemplateError([p.Template])));
            Assert.All(presets, p => Assert.Equal(kind, p.Template.Kind));
        }

        Assert.Equal(DiscordImageSlot.Fanart, DiscordWebhook.Presets(DiscordMessageKind.MovieImport, null)[2].Template.Image);
        Assert.Contains(DiscordWebhook.Presets(DiscordMessageKind.MovieImport, null)[2].Template.Fields!, f => f.Name == "Custom Formats");
    }

    [Fact]
    public void Templates_are_checked_before_they_are_saved()
    {
        static DiscordTemplate Valid(DiscordMessageKind kind = DiscordMessageKind.MovieGrab) => new(kind, "{subject}", null, null, null, DiscordImageSlot.Poster, DiscordImageSlot.None, [new("Quality", "{quality}")]);

        Assert.Null(DiscordWebhook.TemplateError(null));
        Assert.Null(DiscordWebhook.TemplateError([Valid(), Valid(DiscordMessageKind.Request)]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid((DiscordMessageKind)99)]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid(), Valid()]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Thumbnail = (DiscordImageSlot)5 }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Color = 0x1000000 }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Title = new string('t', 257) }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Description = new string('d', 4097) }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Fields = [.. Enumerable.Range(0, 26).Select(_ => new DiscordTemplateField("a", "b"))] }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Fields = [new(" ", "b")] }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Fields = [new("a", " ")] }]));
        Assert.Null(DiscordWebhook.TemplateError([Valid() with { Fields = [new(string.Empty, string.Empty, true)] }]));
        Assert.NotNull(DiscordWebhook.TemplateError([Valid() with { Fields = [new("a", new string('v', 1025))] }]));
    }

    private static DiscordEmbed Rendered(DiscordTemplate template, DiscordSettings? settings) =>
        DiscordWebhook.Payload(Imported(EpisodeFile), (settings ?? new DiscordSettings()) with { Templates = [template] })!.Embeds![0];

    private static EpisodeFileImported Imported(FileRef file) => new(Show, ShowVersion, Episodes, file, null, EpisodeRelease, 2, false, "hardlink") { OccurredAt = Now };

    private static List<EpisodeFileImported> SeasonPack(SeriesRef show, int count, int upgrades) => Enumerable.Range(1, count)
        .Select(n => new EpisodeFileImported(
            show,
            ShowVersion,
            [new EpisodeRef(100 + n, 1, n, $"Episode {n}", AirDate: new DateOnly(2026, 11, n))],
            new FileRef(1000 + n, $"/tv/E{n:00}.mkv", n == 2 ? "Bluray-720p" : "Bluray-1080p", 2_000_000_000, ReleaseGroup: "DEMAND"),
            null,
            EpisodeRelease,
            9,
            n <= upgrades,
            "hardlink")
        { OccurredAt = Now.AddSeconds(n) })
        .ToList();
}
