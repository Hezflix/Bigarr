using System.Globalization;
using System.Text.RegularExpressions;
using Bigarr.Domain.Events;
using Bigarr.Domain.Issues;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Bigarr.Domain.Requests;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Features.Notifications.Discord;

/// <summary>What a template is filled with: the event's placeholder values, and the parts no template text decides.</summary>
/// <param name="Values">Every placeholder of the kind, null when the event has nothing for it.</param>
/// <param name="Color">The event's own color, kept when the template has none.</param>
/// <param name="Url">Where the title links to, as today's message.</param>
/// <param name="AuthorUrl">Where the author links to: Bigarr, on a request or issue message.</param>
public sealed record DiscordTemplateValues(
    DiscordMessageKind Kind,
    IReadOnlyDictionary<string, string?> Values,
    int Color,
    string? Url,
    string? AuthorUrl,
    string? Poster,
    string? Fanart,
    string Timestamp);

/// <param name="Name">The token, without its braces: <c>quality</c> for <c>{quality}</c>.</param>
public sealed record DiscordPlaceholder(string Name, string Description);

/// <param name="Name">standard (today's message), compact or rich.</param>
public sealed record DiscordTemplatePreset(string Name, DiscordTemplate Template);

/// <summary>A rendered message and, for each of its fields, the index of the template field it came from.</summary>
public sealed record DiscordRendered(DiscordEmbed Embed, List<int> FieldSources);

/// <summary>
/// Discord messages the user rewrote (<see cref="DiscordTemplate"/>). A kind with no template keeps today's builder,
/// untouched; its default template (<see cref="DefaultTemplate"/>) is what the editor starts from, and renders today's
/// message exactly, which the tests hold it to.
/// </summary>
public static partial class DiscordWebhook
{
    private static readonly IReadOnlyDictionary<string, string> PlaceholderDescriptions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["subject"] = "The title as the default message heads it: Title (Year), Show - 1x05 - Episode.",
        ["title"] = "The film's or the show's title.",
        ["year"] = "Its year.",
        ["author"] = "The endpoint's author; Bigarr when empty.",
        ["event"] = "What happened, as the default message says it: Movie Imported, Movie Upgraded…",
        ["overview"] = "The overview, cut at 300 characters.",
        ["rating"] = "The TMDB rating.",
        ["genres"] = "Up to five genres.",
        ["links"] = "Links to TMDB, Trakt and IMDb (TheTVDB for a show).",
        ["version"] = "The version's name.",
        ["tags"] = "The version's tags.",
        ["quality"] = "The quality: Bluray-1080p.",
        ["codecs"] = "Video and audio codecs: x265 / EAC3 5.1.",
        ["group"] = "The release group.",
        ["size"] = "The size: 8.5 GB.",
        ["languages"] = "The audio languages.",
        ["subtitles"] = "The subtitle languages.",
        ["release"] = "The release's name.",
        ["indexer"] = "The indexer it came from.",
        ["customFormats"] = "The custom formats it matched.",
        ["customFormatScore"] = "Their score.",
        ["reason"] = "Why it failed or was declined.",
        ["series"] = "The show's title.",
        ["season"] = "The season number; {season:00} pads it.",
        ["episode"] = "The first episode's number; {episode:00} pads it.",
        ["episodes"] = "The episode numbers as the default title shows them: 1x05x06.",
        ["episodeTitle"] = "The episodes' titles.",
        ["episodeCount"] = "How many episodes.",
        ["airDate"] = "The first episode's air date.",
        ["episodeList"] = "One line per imported file.",
        ["requestedBy"] = "Who asked.",
        ["status"] = "The request's status: Pending Approval, Processing, Available…",
        ["seasons"] = "The seasons asked for.",
        ["reportedBy"] = "Who reported the issue.",
        ["issueType"] = "Video, Audio, Subtitle or Other.",
        ["issueStatus"] = "Open or Resolved.",
        ["message"] = "The issue's report, cut at 300 characters.",
        ["affectedSeason"] = "The season the issue is about.",
        ["affectedEpisode"] = "The episode the issue is about.",
        ["commentedBy"] = "Who wrote the comment.",
        ["comment"] = "The comment.",
    };

    private static readonly string[] FilmCommon = ["subject", "title", "year", "author", "event", "overview", "rating", "genres", "links"];
    private static readonly string[] ShowCommon = ["subject", "series", "title", "year", "author", "event", "overview", "genres", "links"];
    private static readonly string[] EpisodeNumbers = ["season", "episode", "episodes", "episodeTitle", "episodeCount", "airDate"];
    private static readonly string[] Grabbed = ["version", "tags", "quality", "group", "size", "release", "indexer", "customFormats", "customFormatScore"];
    private static readonly string[] Imported = ["version", "tags", "quality", "codecs", "group", "size", "languages", "subtitles", "release", "customFormats", "customFormatScore"];
    private static readonly string[] Failed = ["version", "tags", "quality", "group", "size", "release", "reason"];
    private static readonly string[] Requested = ["subject", "title", "year", "event", "requestedBy", "status", "seasons", "reason"];
    private static readonly string[] Reported = ["subject", "title", "year", "event", "reportedBy", "issueType", "issueStatus", "message", "affectedSeason", "affectedEpisode"];

    /// <summary>The placeholders each kind fills, in the order the editor offers them.</summary>
    private static readonly IReadOnlyDictionary<DiscordMessageKind, string[]> KindPlaceholders = new Dictionary<DiscordMessageKind, string[]>
    {
        [DiscordMessageKind.MovieGrab] = [.. FilmCommon, .. Grabbed],
        [DiscordMessageKind.MovieDownloadFailed] = [.. FilmCommon, .. Grabbed, "reason"],
        [DiscordMessageKind.MovieImport] = [.. FilmCommon, .. Imported],
        [DiscordMessageKind.MovieImportFailed] = [.. FilmCommon, .. Failed],
        [DiscordMessageKind.MovieAdded] = FilmCommon,
        [DiscordMessageKind.MovieDeleted] = FilmCommon,
        [DiscordMessageKind.EpisodeGrab] = [.. ShowCommon, .. EpisodeNumbers, .. Grabbed],
        [DiscordMessageKind.EpisodeDownloadFailed] = [.. ShowCommon, .. EpisodeNumbers, .. Grabbed, "reason"],
        [DiscordMessageKind.EpisodeImport] = [.. ShowCommon, .. EpisodeNumbers, .. Imported],
        [DiscordMessageKind.SeasonImport] = [.. ShowCommon, "season", "episodeCount", "episodeList", .. Imported],
        [DiscordMessageKind.EpisodeImportFailed] = [.. ShowCommon, .. EpisodeNumbers, .. Failed],
        [DiscordMessageKind.SeriesAdded] = ShowCommon,
        [DiscordMessageKind.SeriesDeleted] = ShowCommon,
        [DiscordMessageKind.Request] = Requested,
        [DiscordMessageKind.Issue] = Reported,
        [DiscordMessageKind.IssueComment] = [.. Reported, "commentedBy", "comment"],
    };

    /// <summary>The placeholders a kind of message fills, with what each holds.</summary>
    public static List<DiscordPlaceholder> Placeholders(DiscordMessageKind kind) =>
        KindPlaceholders.TryGetValue(kind, out var names) ? names.Select(n => new DiscordPlaceholder(n, PlaceholderDescriptions[n])).ToList() : [];

    /// <summary>The kind of message an event makes, when a template can rewrite it.</summary>
    public static DiscordMessageKind? KindOf(DomainEvent domainEvent) => TemplateValues(domainEvent, DiscordSettings.Default, new DiscordContext())?.Kind;

    /// <summary>
    /// The placeholder values of one event, or null when its message is not one a template rewrites (renames, versions,
    /// health…) or the Discord format posts nothing for it.
    /// </summary>
    public static DiscordTemplateValues? TemplateValues(DomainEvent domainEvent, DiscordSettings? settings, DiscordContext? context)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var s = (settings ?? DiscordSettings.Default).Normalized();
        context ??= new DiscordContext();
        var at = domainEvent.OccurredAt.ToString("O", CultureInfo.InvariantCulture);
        if (!WebhookRouting.SentToDiscord(domainEvent))
        {
            return null;
        }

        return domainEvent switch
        {
            ReleaseGrabbed e => FilmValues(DiscordMessageKind.MovieGrab, s, e.Movie, e.Version, e.Release.Title, "Movie Grabbed", DiscordColor.Standard, at, GrabValues(e.Release)),
            DownloadFailed e => FilmValues(DiscordMessageKind.MovieDownloadFailed, s, e.Movie, e.Version, e.Release.Title, "Download Failed", DiscordColor.Danger, at, [.. GrabValues(e.Release), ("reason", Reason(e))]),
            FileImported e => FilmValues(DiscordMessageKind.MovieImport, s, e.Movie, e.Version, null, "Movie Imported", DiscordColor.Success, at, ImportValues(e.File, e.Release)),
            FileUpgraded e => FilmValues(DiscordMessageKind.MovieImport, s, e.Movie, e.Version, null, "Movie Upgraded", DiscordColor.Upgrade, at, ImportValues(e.File, e.Release)),
            ImportFailed e => FilmValues(DiscordMessageKind.MovieImportFailed, s, e.Movie, e.Version, e.Release.Title, "Import Failed", DiscordColor.Warning, at, FailureValues(e.Release, e.Reason)),
            MovieAdded e => FilmValues(DiscordMessageKind.MovieAdded, s, e.Movie, null, null, "Movie Added", DiscordColor.Success, at, []),
            MovieDeleted e => FilmValues(DiscordMessageKind.MovieDeleted, s, e.Movie, null, null, e.DeletedFiles ? "Movie removed and all files were deleted" : "Movie removed, files were not deleted", DiscordColor.Danger, at, []),
            EpisodeGrabbed e => EpisodeValues(DiscordMessageKind.EpisodeGrab, s, e.Series, e.Version, e.Episodes, "Episode Grabbed", DiscordColor.Standard, at, GrabValues(e.Release)),
            EpisodeDownloadFailed { Series: { } series } e => EpisodeValues(DiscordMessageKind.EpisodeDownloadFailed, s, series, e.Version, e.Episodes, "Download Failed", DiscordColor.Danger, at,
                [.. GrabValues(e.Release), ("reason", FailedReason(e.Reason, e.Blocklisted, e.SearchRequested))]),
            EpisodeFileImported e => EpisodeValues(DiscordMessageKind.EpisodeImport, s, e.Series, e.Version, e.Episodes, e.IsUpgrade ? "Episode Upgraded" : "Episode Imported",
                e.IsUpgrade ? DiscordColor.Upgrade : DiscordColor.Success, at, ImportValues(e.File, e.Release)),
            EpisodeImportFailed { Series: { } series } e => EpisodeValues(DiscordMessageKind.EpisodeImportFailed, s, series, e.Version, e.Episodes, "Import Failed", DiscordColor.Warning, at, FailureValues(e.Release, e.Reason)),
            SeriesAdded e => ShowValues(DiscordMessageKind.SeriesAdded, s, e.Series, Cut(e.Series.Title, TitleLimit), "Series Added", DiscordColor.Success, at, []),
            SeriesDeleted e => ShowValues(DiscordMessageKind.SeriesDeleted, s, e.Series, Cut(e.Series.Title, TitleLimit), e.DeletedFiles ? "Series removed and all files were deleted" : "Series removed, files were not deleted",
                DiscordColor.Danger, at, []),
            _ => RequestValues(domainEvent, at, context),
        };
    }

    /// <summary>The placeholder values of a season pack's gathered imports, as <see cref="EpisodesImport"/> builds its message.</summary>
    public static DiscordTemplateValues SeasonValues(DiscordSettings? settings, IReadOnlyList<EpisodeFileImported> imports)
    {
        ArgumentNullException.ThrowIfNull(imports);
        var s = (settings ?? DiscordSettings.Default).Normalized();
        var ordered = imports.OrderBy(i => i.Episodes.Count == 0 ? int.MaxValue : i.Episodes[0].SeasonNumber)
            .ThenBy(i => i.Episodes.Count == 0 ? int.MaxValue : i.Episodes[0].EpisodeNumber)
            .ToList();
        var series = ordered[^1].Series;
        var version = ordered[^1].Version;
        var episodes = ordered.SelectMany(i => i.Episodes).DistinctBy(e => e.Id).ToList();
        var upgrades = ordered.Count(i => i.IsUpgrade);
        var count = episodes.Count.ToString(CultureInfo.InvariantCulture);
        var description = upgrades == 0 ? $"{count} Episodes Imported"
            : upgrades == ordered.Count ? $"{count} Episodes Upgraded"
            : $"{count} Episodes Imported ({upgrades.ToString(CultureInfo.InvariantCulture)} upgraded)";
        var values = ShowValues(DiscordMessageKind.SeasonImport, s, series, SeasonTitle(series, episodes), description, upgrades == ordered.Count ? DiscordColor.Upgrade : DiscordColor.Success,
            ordered.Max(i => i.OccurredAt).ToString("O", CultureInfo.InvariantCulture),
            [
                ("overview", Cut(series.Overview, OverviewLimit + Ellipsis.Length)),
                ("season", string.Join(", ", episodes.Select(e => e.SeasonNumber).Distinct().Order())),
                ("episodeCount", count),
                ("episodeList", EpisodeLines(series, ordered)),
                ("version", version.Name),
                ("tags", ShowTags(version)),
                ("quality", Same(ordered, i => i.File.Quality)),
                ("codecs", Same(ordered, i => Codecs(i.File.MediaInfo))),
                ("group", Same(ordered, i => i.File.ReleaseGroup)),
                ("size", Bytes(ordered.Sum(i => i.File.Size))),
                ("languages", Same(ordered, i => Streams(i.File.MediaInfo?.AudioLanguages))),
                ("subtitles", Same(ordered, i => Streams(i.File.MediaInfo?.Subtitles))),
                ("release", Same(ordered, i => i.Release?.Title)),
                ("customFormats", Same(ordered, i => Formats(i.File.CustomFormats))),
                ("customFormatScore", Same(ordered, i => i.File.CustomFormatScore?.ToString(CultureInfo.InvariantCulture))),
            ]);
        return values;
    }

    /// <summary>
    /// A template filled with an event's values: every <c>{placeholder}</c> the kind knows replaced, a format applied to
    /// a number (<c>{episode:00}</c>), an unknown token left as it is. A part that ends up blank is left out; so is a
    /// field whose value is blank or whose placeholders are all empty, as Radarr leaves out empty fields. A blank box
    /// (<see cref="DiscordTemplateField.IsBlank()"/>) is kept, as a zero-width space Discord accepts. Not cut yet:
    /// <see cref="Fit"/> does that.
    /// </summary>
    public static DiscordRendered Render(DiscordTemplate template, DiscordTemplateValues values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var fields = new List<DiscordField>();
        var sources = new List<int>();
        var templateFields = template.Fields ?? [];
        for (var i = 0; i < templateFields.Count; i++)
        {
            var field = templateFields[i];
            if (field.IsBlank())
            {
                fields.Add(new DiscordField(BlankText, BlankText, field.Inline));
                sources.Add(i);
                continue;
            }

            var value = Fill(field.Value, values.Values, out var known, out var filled);
            var name = Fill(field.Name, values.Values, out _, out _);
            if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(name) || (known > 0 && filled == 0))
            {
                continue;
            }

            fields.Add(new DiscordField(name, value, field.Inline));
            sources.Add(i);
        }

        var author = Text(template.Author, values);
        var embed = new DiscordEmbed(
            Text(template.Title, values),
            Text(template.Description, values),
            values.Url,
            template.Color ?? values.Color,
            author is null ? null : new DiscordAuthor(author, Url: values.AuthorUrl),
            Slot(template.Thumbnail, values),
            Slot(template.Image, values),
            values.Timestamp,
            fields);
        return new DiscordRendered(embed, sources);
    }

    /// <summary>
    /// The template that renders today's message of that kind, with the settings' field choices: what a kind with no
    /// template posts, and where the editor starts.
    /// </summary>
    public static DiscordTemplate DefaultTemplate(DiscordMessageKind kind, DiscordSettings? settings)
    {
        var s = (settings ?? DiscordSettings.Default).Normalized();
        var grab = s.GrabFields!;
        var import = s.ImportFields!;
        var manual = s.ManualInteractionFields!;
        var grabSlots = (grab.Contains(DiscordGrabField.Poster), grab.Contains(DiscordGrabField.Fanart));
        var importSlots = (import.Contains(DiscordImportField.Poster), import.Contains(DiscordImportField.Fanart));
        var manualSlots = (manual.Contains(DiscordManualInteractionField.Poster), manual.Contains(DiscordManualInteractionField.Fanart));
        return kind switch
        {
            DiscordMessageKind.MovieGrab => Arr(kind, "Movie Grabbed", grabSlots, GrabTemplate(grab, film: true, reason: false)),
            DiscordMessageKind.MovieDownloadFailed => Arr(kind, "Download Failed", grabSlots, GrabTemplate(grab, film: true, reason: true)),
            DiscordMessageKind.MovieImport => Arr(kind, "{event}", importSlots, ImportTemplate(import, film: true)),
            DiscordMessageKind.MovieImportFailed => Arr(kind, "Import Failed", manualSlots, ManualTemplate(manual, film: true)),
            DiscordMessageKind.MovieAdded => Arr(kind, "Movie Added", importSlots, [new("Links", "{links}")]),
            DiscordMessageKind.MovieDeleted => Arr(kind, "{event}", importSlots, [new("Links", "{links}")]),
            DiscordMessageKind.EpisodeGrab => Arr(kind, "Episode Grabbed", grabSlots, GrabTemplate(grab, film: false, reason: false)),
            DiscordMessageKind.EpisodeDownloadFailed => Arr(kind, "Download Failed", grabSlots, GrabTemplate(grab, film: false, reason: true)),
            DiscordMessageKind.EpisodeImport => Arr(kind, "{event}", importSlots, ImportTemplate(import, film: false)),
            DiscordMessageKind.SeasonImport => Arr(kind, "{event}", importSlots, SeasonTemplate(import)),
            DiscordMessageKind.EpisodeImportFailed => Arr(kind, "Import Failed", manualSlots, ManualTemplate(manual, film: false)),
            DiscordMessageKind.SeriesAdded => Arr(kind, "Series Added", importSlots, [new("Links", "{links}")]),
            DiscordMessageKind.SeriesDeleted => Arr(kind, "{event}", importSlots, [new("Links", "{links}")]),
            DiscordMessageKind.Request => new DiscordTemplate(kind, "{subject}", null, "{event}", null, DiscordImageSlot.Poster, DiscordImageSlot.None,
                [new("Requested By", "{requestedBy}", true), new("Request Status", "{status}", true), new("Requested Seasons", "{seasons}", true), new("Reason", "{reason}")]),
            DiscordMessageKind.Issue => new DiscordTemplate(kind, "{subject}", "{message}", "{event}", null, DiscordImageSlot.Poster, DiscordImageSlot.None,
                [new("Reported By", "{reportedBy}", true), new("Issue Type", "{issueType}", true), new("Issue Status", "{issueStatus}", true), .. AffectedTemplate]),
            DiscordMessageKind.IssueComment => new DiscordTemplate(kind, "{subject}", "{message}", "{event}", null, DiscordImageSlot.Poster, DiscordImageSlot.None,
                [new("Comment from {commentedBy}", "{comment}"), .. AffectedTemplate]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a Discord message kind."),
        };
    }

    /// <summary>
    /// Starting points for a kind: <c>standard</c> is today's message, <c>compact</c> the essentials beside the poster,
    /// <c>rich</c> every field and both images.
    /// </summary>
    public static List<DiscordTemplatePreset> Presets(DiscordMessageKind kind, DiscordSettings? settings)
    {
        var standard = DefaultTemplate(kind, settings);
        var everything = DefaultTemplate(kind, (settings ?? DiscordSettings.Default) with
        {
            GrabFields = [.. Enum.GetValues<DiscordGrabField>()],
            ImportFields = [.. Enum.GetValues<DiscordImportField>()],
            ManualInteractionFields = [.. Enum.GetValues<DiscordManualInteractionField>()],
        });
        var seerr = IsSeerr(kind);
        var compact = everything with
        {
            Thumbnail = DiscordImageSlot.Poster,
            Image = DiscordImageSlot.None,
            Fields = (everything.Fields ?? []).Where(f => CompactPlaceholders.Any(p => f.Value.Contains($"{{{p}}}", StringComparison.Ordinal)))
                .Select(f => f with { Inline = f.Value != "{reason}" && f.Value != "{comment}" })
                .ToList(),
        };
        var rich = everything with { Thumbnail = DiscordImageSlot.Poster, Image = seerr ? DiscordImageSlot.None : DiscordImageSlot.Fanart };
        return [new("standard", standard), new("compact", compact), new("rich", rich)];
    }

    /// <summary>What is wrong with templates the form sends, or null: kinds, image slots, colors, lengths, field counts.</summary>
    public static string? TemplateError(IReadOnlyList<DiscordTemplate>? templates)
    {
        if (templates is null)
        {
            return null;
        }

        if (templates.Any(t => !Enum.IsDefined(t.Kind)))
        {
            return "A template is for a kind of message Discord does not have.";
        }

        if (templates.GroupBy(t => t.Kind).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            return $"There are two templates for {twice.Key}.";
        }

        foreach (var t in templates)
        {
            var error = !Enum.IsDefined(t.Thumbnail) || !Enum.IsDefined(t.Image) ? "an image slot is not poster, fanart or none"
                : t.Color is < 0 or > 0xFFFFFF ? "the color is not an RGB color"
                : t.Title?.Length > TitleLimit ? $"the title is longer than {TitleLimit} characters"
                : t.Description?.Length > DescriptionLimit ? $"the description is longer than {DescriptionLimit} characters"
                : t.Author?.Length > AuthorLimit ? $"the author is longer than {AuthorLimit} characters"
                : t.Fields?.Count > FieldCountLimit ? $"it has more than {FieldCountLimit} fields, as many as Discord shows"
                : t.Fields?.Any(f => !f.IsBlank() && (string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.Value))) == true ? "a field has a label and no value, or a value and no label"
                : t.Fields?.Any(f => f.Name.Length > FieldNameLimit) == true ? $"a field's label is longer than {FieldNameLimit} characters"
                : t.Fields?.Any(f => f.Value.Length > FieldValueLimit) == true ? $"a field's value is longer than {FieldValueLimit} characters"
                : null;
            if (error is not null)
            {
                return $"The {t.Kind} template: {error}.";
            }
        }

        return null;
    }

    /// <summary>What a blank box shows in its label and value: a zero-width space, as Discord refuses an empty field.</summary>
    public const string BlankText = "\u200b";

    /// <summary>The request and issue messages, laid out as Seerr's: they mention the people concerned.</summary>
    public static bool IsSeerr(DiscordMessageKind kind) => kind is DiscordMessageKind.Request or DiscordMessageKind.Issue or DiscordMessageKind.IssueComment;

    /// <summary>The fields a compact preset keeps.</summary>
    private static readonly string[] CompactPlaceholders = ["quality", "size", "version", "episodeCount", "reason", "requestedBy", "status", "reportedBy", "issueType", "comment"];

    private static readonly DiscordTemplateField[] AffectedTemplate = [new("Affected Season", "{affectedSeason}", true), new("Affected Episode", "{affectedEpisode}", true)];

    private static DiscordTemplate Arr(DiscordMessageKind kind, string description, (bool Poster, bool Fanart) slots, List<DiscordTemplateField> fields) => new(
        kind,
        "{subject}",
        description,
        "{author}",
        null,
        slots.Poster ? DiscordImageSlot.Poster : DiscordImageSlot.None,
        slots.Fanart ? DiscordImageSlot.Fanart : DiscordImageSlot.None,
        fields);

    private static List<DiscordTemplateField> GrabTemplate(IReadOnlyCollection<DiscordGrabField> chosen, bool film, bool reason) => new TemplateFields()
        .Add(reason, "Reason", "{reason}")
        .Add(chosen.Contains(DiscordGrabField.Overview), "Overview", "{overview}")
        .Add(film && chosen.Contains(DiscordGrabField.Rating), "Rating", "{rating}")
        .Add(chosen.Contains(DiscordGrabField.Genres), "Genres", "{genres}")
        .Add(chosen.Contains(DiscordGrabField.Version), "Version", "{version}", inline: true)
        .Add(chosen.Contains(DiscordGrabField.Quality), "Quality", "{quality}", inline: true)
        .Add(chosen.Contains(DiscordGrabField.Group), "Group", "{group}")
        .Add(chosen.Contains(DiscordGrabField.Size), "Size", "{size}", inline: true)
        .Add(chosen.Contains(DiscordGrabField.Links), "Links", "{links}")
        .Add(chosen.Contains(DiscordGrabField.Release), "Release", Fence + "{release}" + Fence)
        .Add(chosen.Contains(DiscordGrabField.Indexer), "Indexer", "{indexer}")
        .Add(chosen.Contains(DiscordGrabField.CustomFormats), "Custom Formats", "{customFormats}")
        .Add(chosen.Contains(DiscordGrabField.CustomFormatScore), "Custom Format Score", "{customFormatScore}")
        .Add(chosen.Contains(DiscordGrabField.Tags), "Tags", "{tags}")
        .Fields;

    private static List<DiscordTemplateField> ImportTemplate(IReadOnlyCollection<DiscordImportField> chosen, bool film) => new TemplateFields()
        .Add(chosen.Contains(DiscordImportField.Overview), "Overview", "{overview}")
        .Add(film && chosen.Contains(DiscordImportField.Rating), "Rating", "{rating}")
        .Add(chosen.Contains(DiscordImportField.Genres), "Genres", "{genres}")
        .Add(chosen.Contains(DiscordImportField.Version), "Version", "{version}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Quality), "Quality", "{quality}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Codecs), "Codecs", "{codecs}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Group), "Group", "{group}")
        .Add(chosen.Contains(DiscordImportField.Size), "Size", "{size}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Languages), "Languages", "{languages}")
        .Add(chosen.Contains(DiscordImportField.Subtitles), "Subtitles", "{subtitles}")
        .Add(chosen.Contains(DiscordImportField.Links), "Links", "{links}")
        .Add(chosen.Contains(DiscordImportField.Release), "Release", Fence + "{release}" + Fence)
        .Add(chosen.Contains(DiscordImportField.Tags), "Tags", "{tags}")
        .Add(chosen.Contains(DiscordImportField.CustomFormats), "Custom Formats", "{customFormats}")
        .Add(chosen.Contains(DiscordImportField.CustomFormatScore), "Custom Format Score", "{customFormatScore}")
        .Fields;

    /// <summary>The gathered season: the size and codecs move up beside the quality, and the episodes come before the rest.</summary>
    private static List<DiscordTemplateField> SeasonTemplate(IReadOnlyCollection<DiscordImportField> chosen) => new TemplateFields()
        .Add(chosen.Contains(DiscordImportField.Overview), "Overview", "{overview}")
        .Add(chosen.Contains(DiscordImportField.Genres), "Genres", "{genres}")
        .Add(chosen.Contains(DiscordImportField.Version), "Version", "{version}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Quality), "Quality", "{quality}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Size), "Size", "{size}", inline: true)
        .Add(chosen.Contains(DiscordImportField.Codecs), "Codecs", "{codecs}", inline: true)
        .Add(true, "Episodes", "{episodeList}")
        .Add(chosen.Contains(DiscordImportField.Group), "Group", "{group}")
        .Add(chosen.Contains(DiscordImportField.Languages), "Languages", "{languages}")
        .Add(chosen.Contains(DiscordImportField.Subtitles), "Subtitles", "{subtitles}")
        .Add(chosen.Contains(DiscordImportField.Links), "Links", "{links}")
        .Add(chosen.Contains(DiscordImportField.Release), "Release", Fence + "{release}" + Fence)
        .Add(chosen.Contains(DiscordImportField.Tags), "Tags", "{tags}")
        .Add(chosen.Contains(DiscordImportField.CustomFormats), "Custom Formats", "{customFormats}")
        .Add(chosen.Contains(DiscordImportField.CustomFormatScore), "Custom Format Score", "{customFormatScore}")
        .Fields;

    /// <summary>Sonarr's import failure has no rating, genres nor group.</summary>
    private static List<DiscordTemplateField> ManualTemplate(IReadOnlyCollection<DiscordManualInteractionField> chosen, bool film) => new TemplateFields()
        .Add(true, "Reason", "{reason}")
        .Add(chosen.Contains(DiscordManualInteractionField.Overview), "Overview", "{overview}")
        .Add(film && chosen.Contains(DiscordManualInteractionField.Rating), "Rating", "{rating}")
        .Add(film && chosen.Contains(DiscordManualInteractionField.Genres), "Genres", "{genres}")
        .Add(chosen.Contains(DiscordManualInteractionField.Version), "Version", "{version}", inline: true)
        .Add(chosen.Contains(DiscordManualInteractionField.Quality), "Quality", "{quality}", inline: true)
        .Add(film && chosen.Contains(DiscordManualInteractionField.Group), "Group", "{group}")
        .Add(chosen.Contains(DiscordManualInteractionField.Size), "Size", "{size}", inline: true)
        .Add(chosen.Contains(DiscordManualInteractionField.Links), "Links", "{links}")
        .Add(chosen.Contains(DiscordManualInteractionField.DownloadTitle), "Download", Fence + "{release}" + Fence)
        .Add(chosen.Contains(DiscordManualInteractionField.Tags), "Tags", "{tags}")
        .Fields;

    private static IEnumerable<(string, string?)> GrabValues(ReleaseRef release) =>
    [
        ("quality", release.Quality),
        ("group", release.ReleaseGroup),
        ("size", release.Size > 0 ? Bytes(release.Size) : null),
        ("release", release.Title),
        ("indexer", release.Indexer),
        ("customFormats", Formats(release.CustomFormats)),
        ("customFormatScore", release.CustomFormatScore?.ToString(CultureInfo.InvariantCulture)),
    ];

    private static IEnumerable<(string, string?)> ImportValues(FileRef file, ReleaseRef? release) =>
    [
        ("quality", file.Quality),
        ("codecs", Codecs(file.MediaInfo)),
        ("group", file.ReleaseGroup),
        ("size", Bytes(file.Size)),
        ("languages", Streams(file.MediaInfo?.AudioLanguages)),
        ("subtitles", Streams(file.MediaInfo?.Subtitles)),
        ("release", file.SceneName ?? release?.Title),
        ("customFormats", Formats(file.CustomFormats)),
        ("customFormatScore", file.CustomFormatScore?.ToString(CultureInfo.InvariantCulture)),
    ];

    private static IEnumerable<(string, string?)> FailureValues(ReleaseRef release, string reason) =>
    [
        ("quality", release.Quality),
        ("group", release.ReleaseGroup),
        ("size", release.Size > 0 ? Bytes(release.Size) : null),
        ("release", release.Title),
        ("reason", reason),
    ];

    private static DiscordTemplateValues FilmValues(DiscordMessageKind kind, DiscordSettings s, MovieRef? movie, VersionRef? version, string? titleWithoutFilm, string description, DiscordColor color, string at,
        IEnumerable<(string, string?)> extra)
    {
        var values = Values(kind,
        [
            ("subject", movie is null ? titleWithoutFilm : Title(movie)),
            ("title", movie?.Title),
            ("year", movie?.Year is int year && year > 0 ? year.ToString(CultureInfo.InvariantCulture) : null),
            ("author", s.Author ?? InstanceName),
            ("event", description),
            ("overview", Overview(movie)),
            ("rating", Rating(movie)),
            ("genres", Genres(movie)),
            ("links", Links(movie)),
            ("version", version?.Name),
            ("tags", Tags(version)),
            .. extra,
        ]);
        return new DiscordTemplateValues(kind, values, (int)color, movie is { TmdbId: > 0 } ? $"https://www.themoviedb.org/movie/{movie.TmdbId}" : null, null,
            Image(movie, ImageType.Poster, chosen: true)?.Url, Image(movie, ImageType.Fanart, chosen: true)?.Url, at);
    }

    private static DiscordTemplateValues EpisodeValues(DiscordMessageKind kind, DiscordSettings s, SeriesRef series, SeriesVersionRef? version, List<EpisodeRef> episodes, string description, DiscordColor color,
        string at, IEnumerable<(string, string?)> extra)
    {
        var first = episodes.Count == 0 ? null : episodes[0];
        var numbers = first is null ? null
            : series.Type == SeriesType.Daily ? first.AirDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : $"{first.SeasonNumber.ToString(CultureInfo.InvariantCulture)}{string.Concat(episodes.Select(e => $"x{e.EpisodeNumber:00}"))}";
        return ShowValues(kind, s, series, EpisodeTitle(series, episodes), description, color, at,
        [
            ("overview", EpisodeOverview(series, episodes)),
            ("season", first?.SeasonNumber.ToString(CultureInfo.InvariantCulture)),
            ("episode", first?.EpisodeNumber.ToString(CultureInfo.InvariantCulture)),
            ("episodes", numbers),
            ("episodeTitle", episodes.Count == 0 ? null : string.Join(" + ", episodes.Select(e => e.Title))),
            ("episodeCount", episodes.Count.ToString(CultureInfo.InvariantCulture)),
            ("airDate", first?.AirDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("version", version?.Name),
            ("tags", ShowTags(version)),
            .. extra,
        ]);
    }

    /// <param name="extra">Later values win over the show's own: an episode's overview over the show's.</param>
    private static DiscordTemplateValues ShowValues(DiscordMessageKind kind, DiscordSettings s, SeriesRef series, string? subject, string description, DiscordColor color, string at, IEnumerable<(string, string?)> extra)
    {
        var values = Values(kind,
        [
            ("subject", subject),
            ("series", series.Title),
            ("title", series.Title),
            ("year", series.Year > 0 ? series.Year.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("author", s.Author ?? InstanceName),
            ("event", description),
            ("overview", Cut(series.Overview, OverviewLimit + Ellipsis.Length)),
            ("genres", series.Genres is { Count: > 0 } genres ? string.Join(", ", genres.Take(5)) : null),
            ("links", ShowLinks(series)),
            .. extra,
        ]);
        return new DiscordTemplateValues(kind, values, (int)color, series.TvdbId is > 0 ? $"http://thetvdb.com/?tab=series&id={series.TvdbId}" : null, null,
            ShowImage(series, ImageType.Poster, chosen: true)?.Url, ShowImage(series, ImageType.Fanart, chosen: true)?.Url, at);
    }

    /// <summary>The request and issue messages, Seerr's: the event is the author, linking to Bigarr.</summary>
    private static DiscordTemplateValues? RequestValues(DomainEvent domainEvent, string at, DiscordContext context)
    {
        DiscordTemplateValues RequestOf(RequestRef request, string title, string status, SeerrColor color, string? reason = null) => new(
            DiscordMessageKind.Request,
            Values(DiscordMessageKind.Request,
            [
                ("subject", Subject(request.Title, request.Year)),
                ("title", request.Title),
                ("year", request.Year > 0 ? request.Year.Value.ToString(CultureInfo.InvariantCulture) : null),
                ("event", title),
                ("requestedBy", request.RequestedBy),
                ("status", status),
                ("seasons", request.MediaType == RequestMediaType.Series && request.Seasons.Count > 0 ? string.Join(", ", request.Seasons.Order()) : null),
                ("reason", reason),
            ]),
            (int)color,
            DiscoverUrl(context.ApplicationUrl, request.MediaType, request.TmdbId, request.TvdbId),
            AuthorLink(context),
            Absolute(request.PosterUrl),
            null,
            at);

        DiscordTemplateValues IssueOf(IssueRef issue, string title, SeerrColor color, DiscordMessageKind kind = DiscordMessageKind.Issue, params (string, string?)[] extra) => new(
            kind,
            Values(kind,
            [
                ("subject", Subject(issue.Title, issue.Year)),
                ("title", issue.Title),
                ("year", issue.Year > 0 ? issue.Year.Value.ToString(CultureInfo.InvariantCulture) : null),
                ("event", title),
                ("reportedBy", issue.ReportedBy),
                ("issueType", IssueName(issue)),
                ("issueStatus", issue.Status == IssueStatus.Open ? "Open" : "Resolved"),
                ("message", Message(issue.Message)),
                ("affectedSeason", issue.SeasonNumber?.ToString(CultureInfo.InvariantCulture)),
                ("affectedEpisode", issue.EpisodeLabel),
                .. extra,
            ]),
            (int)color,
            IssueUrl(context.ApplicationUrl, issue.Id),
            AuthorLink(context),
            Absolute(issue.PosterUrl),
            null,
            at);

        return domainEvent switch
        {
            RequestCreated { AutoApproved: false } e => RequestOf(e.Request, $"New {Kind(e.Request)} Request", "Pending Approval", SeerrColor.Orange),
            RequestApproved e => RequestOf(e.Request, e.AutoApproved ? $"{Kind(e.Request)} Request Automatically Approved" : $"{Kind(e.Request)} Request Approved", "Processing", SeerrColor.Purple),
            RequestDeclined e => RequestOf(e.Request, $"{Kind(e.Request)} Request Declined", "Declined", SeerrColor.Red, e.Reason),
            RequestAvailable e => RequestOf(e.Request, $"{Kind(e.Request)} Request Now Available", "Available", SeerrColor.Green),
            RequestFailed e => RequestOf(e.Request, $"{Kind(e.Request)} Request Failed", "Failed", SeerrColor.Red),
            IssueCreated e => IssueOf(e.Issue, $"New {IssueName(e.Issue)} Issue Reported", SeerrColor.Red),
            IssueCommented e => IssueOf(e.Issue, $"New Comment on {IssueName(e.Issue)} Issue", SeerrColor.Orange, DiscordMessageKind.IssueComment, ("commentedBy", e.CommentedBy), ("comment", e.Message)),
            IssueResolved e => IssueOf(e.Issue with { Status = IssueStatus.Resolved }, $"{IssueName(e.Issue)} Issue Resolved", SeerrColor.Green),
            IssueReopened e => IssueOf(e.Issue with { Status = IssueStatus.Open }, $"{IssueName(e.Issue)} Issue Reopened", SeerrColor.Red),
            _ => null,
        };
    }

    private static string? AuthorLink(DiscordContext context) => string.IsNullOrWhiteSpace(context.ApplicationUrl) ? null : context.ApplicationUrl;

    /// <summary>Every placeholder of the kind, null for those the event has nothing for; a later pair wins.</summary>
    private static Dictionary<string, string?> Values(DiscordMessageKind kind, IEnumerable<(string Name, string? Value)> pairs)
    {
        var values = KindPlaceholders[kind].ToDictionary(n => n, _ => (string?)null, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in pairs.Where(p => values.ContainsKey(p.Name)))
        {
            values[name] = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return values;
    }

    private static string? Text(string? template, DiscordTemplateValues values) => Fill(template, values.Values, out _, out _) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static DiscordImage? Slot(DiscordImageSlot slot, DiscordTemplateValues values) => slot switch
    {
        DiscordImageSlot.Poster when values.Poster is { } poster => new DiscordImage(poster),
        DiscordImageSlot.Fanart when values.Fanart is { } fanart => new DiscordImage(fanart),
        _ => null,
    };

    /// <summary>The template with its known tokens replaced, and how many there were and how many had a value.</summary>
    private static string? Fill(string? template, IReadOnlyDictionary<string, string?> values, out int known, out int filled)
    {
        var (k, f) = (0, 0);
        var text = template is null ? null : TokenPattern().Replace(template, match =>
        {
            if (!values.TryGetValue(match.Groups["name"].Value, out var value))
            {
                return match.Value;
            }

            k++;
            if (value is null)
            {
                return string.Empty;
            }

            f++;
            return match.Groups["format"].Success ? Format(value, match.Groups["format"].Value) : value;
        });
        (known, filled) = (k, f);
        return text;
    }

    /// <summary>A number in a .NET numeric format (<c>00</c>, <c>#,0</c>); any other value, or a format .NET refuses, as it is.</summary>
    private static string Format(string value, string format)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return value;
        }

        try
        {
            return number.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return value;
        }
    }

    [GeneratedRegex(@"\{(?<name>[A-Za-z]+)(?::(?<format>[^{}\r\n]{1,16}))?\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TokenPattern();

    private sealed class TemplateFields
    {
        public List<DiscordTemplateField> Fields { get; } = [];

        public TemplateFields Add(bool chosen, string name, string value, bool inline = false)
        {
            if (chosen)
            {
                Fields.Add(new DiscordTemplateField(name, value, inline));
            }

            return this;
        }
    }
}
