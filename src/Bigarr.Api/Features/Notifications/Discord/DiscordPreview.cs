using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Events;
using Bigarr.Domain.Issues;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Bigarr.Domain.Requests;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Features.Notifications.Discord;

/// <summary>A film from the library, as its events would describe it: the version with a file, that file and the release it came from.</summary>
/// <param name="OtherVersion">Another version of the film, the previous default of a default version change; null when it has one.</param>
public sealed record PreviewFilm(MovieRef Movie, VersionRef Version, FileRef File, ReleaseRef Release, VersionRef? OtherVersion = null);

/// <summary>A show from the library, as its events would describe it: a version, one episode file, its episodes and its release.</summary>
public sealed record PreviewSeries(SeriesRef Series, SeriesVersionRef Version, List<EpisodeRef> Episodes, FileRef File, ReleaseRef Release);

/// <summary>One message of the preview.</summary>
/// <param name="Kind">The kind a template can rewrite; null for a message with fixed wording.</param>
/// <param name="FieldSources">For each field of the message, the index of the template field it comes from.</param>
/// <param name="Values">The sample's placeholder values; where the sample has none, a made-up one (<see cref="DiscordPreview.Samples"/>).</param>
/// <param name="Gathered">A season pack's episode imports, gathered into one message.</param>
public sealed record DiscordPreviewItem(string EventType, DiscordPayload Payload, DiscordMessageKind? Kind, List<int>? FieldSources, Dictionary<string, string?>? Values, bool Gathered);

/// <summary>
/// What the Discord form shows before anything is posted: one sample event per message the Discord format sends, built
/// around a film and a show of the library, run through <see cref="DiscordWebhook.Payload"/> as a delivery would be.
/// A message a template can rewrite is filled in everywhere: a placeholder the library's film or show has nothing for
/// (no custom format matched, no tag, no subtitle…) takes a made-up value, so each field is there to see and edit
/// while the message is configured. Nothing here reaches Discord.
/// </summary>
public static class DiscordPreview
{
    private const string Client = "qBittorrent";
    private const string ClientType = "QBittorrent";
    private const string DownloadId = "0123456789ABCDEF";
    private const string Requester = "requester";
    private const string Approver = "admin";

    /// <summary>
    /// The Discord message for every event type the Discord format posts, in the catalog's order, and a season pack's
    /// gathered episode imports right after the single episode import.
    /// </summary>
    public static List<DiscordPreviewItem> All(PreviewFilm? film, PreviewSeries? series, DiscordSettings? settings, DateTime now, string? applicationUrl)
    {
        film ??= SampleFilm(now);
        series ??= SampleSeries(now);
        var context = new DiscordContext(applicationUrl);
        var items = new List<DiscordPreviewItem>();
        foreach (var type in DomainEventCatalog.Entries.Where(e => WebhookRouting.SentToDiscord(e.Type)).Select(e => e.Type))
        {
            if (Event(type, film, series, now) is { } sample && DiscordWebhook.Payload(sample, settings, context) is { } payload)
            {
                items.Add(Item(type, payload, DiscordWebhook.TemplateValues(sample, settings, context), settings, context, gathered: false));
            }

            if (type == DomainEventCatalog.NameOf(typeof(EpisodeFileImported)))
            {
                var pack = SeasonPack(series, now);
                items.Add(Item(type, DiscordWebhook.Payload(pack, settings, context)!, DiscordWebhook.SeasonValues(settings, pack), settings, context, gathered: true));
            }
        }

        return items;
    }

    /// <summary>Three episodes of the show, imported one file at a time, as a season pack is.</summary>
    public static List<EpisodeFileImported> SeasonPack(PreviewSeries series, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(series);
        var first = series.Episodes.Count > 0 ? series.Episodes[0] : new EpisodeRef(0, 1, 1, "Pilot");
        return Enumerable.Range(0, 3)
            .Select(i => new EpisodeFileImported(
                series.Series,
                series.Version,
                [first with { Id = first.Id + i, EpisodeNumber = first.EpisodeNumber + i, Title = i == 0 ? first.Title : $"Episode {first.EpisodeNumber + i}", Overview = i == 0 ? first.Overview : null }],
                series.File with { Id = series.File.Id + i },
                null,
                series.Release,
                2,
                false,
                "hardlink",
                Client,
                ClientType,
                DownloadId)
            { OccurredAt = now })
            .ToList();
    }

    /// <summary>
    /// A made-up value for each placeholder an event may leave empty, shown in the preview when the library's film or
    /// show has nothing for it.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Samples = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["subject"] = "Sample Film (2024)",
        ["title"] = "Sample Film",
        ["year"] = "2024",
        ["author"] = "Bigarr",
        ["event"] = "Movie Imported",
        ["overview"] = "What a title from your library will look like in the channel.",
        ["rating"] = "7.5",
        ["genres"] = "Drama, Thriller",
        ["links"] = "[TMDb](https://www.themoviedb.org)",
        ["version"] = "default",
        ["tags"] = "sample-tag",
        ["quality"] = "Bluray-1080p",
        ["codecs"] = "x265 / EAC3 5.1",
        ["group"] = "GROUP",
        ["size"] = "8.5 GB",
        ["languages"] = "English / French",
        ["subtitles"] = "English / French",
        ["release"] = "Sample.Film.2024.1080p.BluRay.x265-GROUP",
        ["indexer"] = "Example indexer",
        ["customFormats"] = "Sample format, Another format",
        ["customFormatScore"] = "100",
        ["reason"] = "A sample reason",
        ["series"] = "Sample Show",
        ["season"] = "1",
        ["episode"] = "1",
        ["episodes"] = "1x01",
        ["episodeTitle"] = "Pilot",
        ["episodeCount"] = "1",
        ["airDate"] = "2024-01-01",
        ["episodeList"] = "1x01 Pilot",
        ["requestedBy"] = Requester,
        ["status"] = "Pending Approval",
        ["seasons"] = "1, 2",
        ["reportedBy"] = Requester,
        ["issueType"] = "Audio",
        ["issueStatus"] = "Open",
        ["message"] = "The audio is out of sync from the start.",
        ["affectedSeason"] = "1",
        ["affectedEpisode"] = "1",
        ["commentedBy"] = Approver,
        ["comment"] = "Looking into it.",
    };

    /// <summary>
    /// The message, and what the editor needs to map it back to its template: which template field each field comes
    /// from. A message a template can rewrite is rendered from its template (the user's, else the default, which is
    /// today's message) with a sample in each empty placeholder.
    /// </summary>
    private static DiscordPreviewItem Item(string type, DiscordPayload payload, DiscordTemplateValues? values, DiscordSettings? settings, DiscordContext context, bool gathered)
    {
        if (values is null)
        {
            return new DiscordPreviewItem(type, payload, null, null, null, gathered);
        }

        var filled = values with
        {
            Values = values.Values.ToDictionary(v => v.Key, v => string.IsNullOrWhiteSpace(v.Value) ? Samples.GetValueOrDefault(v.Key) : v.Value, StringComparer.Ordinal),
        };
        var template = settings?.Template(values.Kind) ?? DiscordWebhook.DefaultTemplate(values.Kind, settings);
        var shown = DiscordWebhook.Templated(template, filled, settings, context);
        var count = shown.Embeds?.FirstOrDefault()?.Fields?.Count ?? 0;
        var sources = DiscordWebhook.Render(template, filled).FieldSources.Take(count).ToList();
        return new DiscordPreviewItem(type, shown, values.Kind, sources, filled.Values.ToDictionary(), gathered);
    }

    /// <summary>A sample of one event type around the film and the show; null for a type Discord is not sent.</summary>
    public static DomainEvent? Event(string eventType, PreviewFilm film, PreviewSeries series, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(film);
        ArgumentNullException.ThrowIfNull(series);
        var (m, v, f, r) = (film.Movie, film.Version, film.File, film.Release);
        var previous = f with { Id = f.Id + 1, Quality = PreviousQuality(f.Quality), Path = Path.Combine(Path.GetDirectoryName(f.Path) ?? string.Empty, "previous.mkv") };
        var request = RequestOf(m);
        var issue = IssueOf(m, v);
        var name = DomainEventCatalog.Entries.FirstOrDefault(e => e.Type == eventType).Clr?.Name;
        DomainEvent? sample = name switch
        {
            nameof(ReleaseGrabbed) => new ReleaseGrabbed(m, v, r, 1, Client, DownloadId, "rss", ClientType),
            nameof(FileImported) => new FileImported(m, v, f, r, 1, false, "hardlink", Client, ClientType, DownloadId),
            nameof(FileUpgraded) => new FileUpgraded(m, v, f, previous, r, 1, false, "hardlink", Client, ClientType, DownloadId),
            nameof(FileRenamed) => new FileRenamed(m, v, f, previous.Path),
            nameof(MovieAdded) => new MovieAdded(m, v),
            nameof(MovieDeleted) => new MovieDeleted(m, false, [v]),
            nameof(FileDeleted) => new FileDeleted(m, v, f, "recycled"),
            nameof(VersionAdded) => new VersionAdded(m, v),
            nameof(VersionDeleted) => new VersionDeleted(m, v, false),
            nameof(DefaultVersionChanged) => new DefaultVersionChanged(m, v, film.OtherVersion),
            nameof(HealthIssueRaised) => new HealthIssueRaised("IndexerStatusCheck", HealthIssueType.Warning, "Indexers unavailable due to failures: Example indexer"),
            nameof(HealthIssueResolved) => new HealthIssueResolved("IndexerStatusCheck", "Indexers unavailable due to failures: Example indexer", HealthIssueType.Warning),
            nameof(ImportFailed) => new ImportFailed(m, v, r, 1, "No files found are eligible for import", Client, ClientType, DownloadId),
            nameof(DownloadFailed) => new DownloadFailed(m, v, r, 1, "The download client reported the download as failed", true, true),
            nameof(TestEvent) => new TestEvent("Bigarr can reach this channel."),
            nameof(EpisodeGrabbed) => new EpisodeGrabbed(series.Series, series.Version, series.Episodes, series.Release, 2, Client, DownloadId, "rss", ClientType),
            nameof(EpisodeFileImported) => new EpisodeFileImported(series.Series, series.Version, series.Episodes, series.File, null, series.Release, 2, false, "hardlink", Client, ClientType, DownloadId),
            nameof(EpisodeFileRenamed) => new EpisodeFileRenamed(series.Series, series.Version, [new RenamedFileRef(series.File, Path.Combine(series.Version.Folder ?? string.Empty, "previous.mkv"), "previous.mkv")]),
            nameof(SeriesAdded) => new SeriesAdded(series.Series, series.Version),
            nameof(SeriesDeleted) => new SeriesDeleted(series.Series, false, [series.Version]),
            nameof(SeriesVersionDeleted) => new SeriesVersionDeleted(series.Series, series.Version, false),
            nameof(EpisodeFileDeleted) => new EpisodeFileDeleted(series.Series, series.Version, series.Episodes, series.File, "recycled"),
            nameof(EpisodeImportFailed) => new EpisodeImportFailed(series.Series, series.Version, series.Episodes, series.Release, 2, "No files found are eligible for import", Client, ClientType, DownloadId),
            nameof(EpisodeDownloadFailed) => new EpisodeDownloadFailed(series.Series, series.Version, series.Episodes, series.Release, 2, "The download client reported the download as failed", true, true),
            nameof(RequestCreated) => new RequestCreated(request, false),
            nameof(RequestApproved) => new RequestApproved(request, Approver, false),
            nameof(RequestDeclined) => new RequestDeclined(request, Approver, "Already in the library"),
            nameof(RequestAvailable) => new RequestAvailable(request),
            nameof(RequestFailed) => new RequestFailed(request, "No release matched the profile", false),
            nameof(IssueCreated) => new IssueCreated(issue),
            nameof(IssueCommented) => new IssueCommented(issue, 1, "Looking into it.", Approver, 1),
            nameof(IssueResolved) => new IssueResolved(issue with { Status = IssueStatus.Resolved }, Approver),
            nameof(IssueReopened) => new IssueReopened(issue, Requester),
            _ => null,
        };
        return sample is null ? null : sample with { OccurredAt = now };
    }

    /// <summary>A made-up film, for a library with no film on disk yet.</summary>
    public static PreviewFilm SampleFilm(DateTime now)
    {
        const string folder = "/movies/Sample Film (2024)";
        const string releaseTitle = "Sample.Film.2024.1080p.BluRay.x264-GROUP";
        var movie = new MovieRef(0, 0, null, "Sample Film", 2024, "What a film from your library will look like in the channel.", ["Drama"]);
        var version = new VersionRef(0, "default", VersionMode.Managed, true, true, "HD-1080p", folder, null, Path.Combine(folder, "Sample Film (2024) [Bluray-1080p].mkv"), 8_500_000_000);
        var release = new ReleaseRef(releaseTitle, "Bluray-1080p", "Example indexer", 8_500_000_000, "GROUP", 42, null, 1, ["English"]);
        var file = new FileRef(
            0, version.FilePath!, "Bluray-1080p", 8_500_000_000, RelativePath: "Sample Film (2024) [Bluray-1080p].mkv", QualityVersion: 1, ReleaseGroup: "GROUP", SceneName: releaseTitle,
            Languages: ["English"], MediaInfo: new MediaInfoRef(5.1, "DTS", ["eng"], 1920, 1080, ["eng"], "x264", null, null), DateAdded: now);
        return new PreviewFilm(movie, version, file, release);
    }

    /// <summary>A made-up show, for a library with no episode on disk yet.</summary>
    public static PreviewSeries SampleSeries(DateTime now)
    {
        const string folder = "/tv/Sample Show";
        const string releaseTitle = "Sample.Show.S01E01.1080p.WEB-DL.H.264-GROUP";
        var series = new SeriesRef(0, null, null, null, "Sample Show", 2024, SeriesType.Standard, "What a show from your library will look like in the channel.", ["Drama"]);
        var version = new SeriesVersionRef(0, "default", true, true, "HD-1080p", folder);
        var episodes = new List<EpisodeRef> { new(0, 1, 1, "Pilot", AirDate: DateOnly.FromDateTime(now)) };
        var release = new ReleaseRef(releaseTitle, "WEBDL-1080p", "Example indexer", 2_100_000_000, "GROUP", 42, null, 1, ["English"]);
        var file = new FileRef(
            0, Path.Combine(folder, "Season 01", "Sample Show - S01E01 - Pilot [WEBDL-1080p].mkv"), "WEBDL-1080p", 2_100_000_000, RelativePath: "Season 01/Sample Show - S01E01 - Pilot [WEBDL-1080p].mkv",
            QualityVersion: 1, ReleaseGroup: "GROUP", SceneName: releaseTitle, Languages: ["English"], MediaInfo: new MediaInfoRef(5.1, "EAC3", ["eng"], 1920, 1080, ["eng"], "h264", null, null), DateAdded: now);
        return new PreviewSeries(series, version, episodes, file, release);
    }

    /// <summary>The release a file came from, as far as the file remembers it: its scene name, quality, group and languages.</summary>
    public static ReleaseRef ReleaseOf(FileRef file, string? indexer) => new(
        file.SceneName ?? Path.GetFileNameWithoutExtension(file.RelativePath ?? file.Path),
        file.Quality,
        indexer,
        file.Size,
        file.ReleaseGroup,
        null,
        null,
        file.QualityVersion,
        file.Languages,
        file.IndexerFlags,
        file.CustomFormats,
        file.CustomFormatIds,
        file.CustomFormatScore);

    private static string? PreviousQuality(string? quality) => quality switch
    {
        null => null,
        _ when quality.Contains("2160p", StringComparison.Ordinal) => quality.Replace("2160p", "1080p", StringComparison.Ordinal),
        _ when quality.Contains("1080p", StringComparison.Ordinal) => quality.Replace("1080p", "720p", StringComparison.Ordinal),
        _ => quality,
    };

    private static string? Poster(MovieRef movie) => movie.Images?.FirstOrDefault(i => i.CoverType == ImageType.Poster)?.RemoteUrl;

    private static RequestRef RequestOf(MovieRef movie) =>
        new(1, RequestMediaType.Movie, movie.TmdbId == 0 ? null : movie.TmdbId, null, movie.Title, movie.Year, Poster(movie), false, [], Requester, 0);

    private static IssueRef IssueOf(MovieRef movie, VersionRef version) =>
        new(1, IssueType.Audio, IssueScope.Movie, IssueStatus.Open, RequestMediaType.Movie, movie.TmdbId == 0 ? null : movie.TmdbId, null, movie.Title, movie.Year, Poster(movie),
            null, null, version.Name, "The audio is out of sync from the start.", Requester, 0);
}
