using System.Globalization;
using Bigarr.Domain.Events;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Features.Notifications.Discord;

/// <summary>
/// Series events as Sonarr's Discord connection posts them (<c>NzbDrone.Core/Notifications/Discord/Discord.cs</c>): the
/// title is <c>Show - 1x05 - Episode</c> (<c>Show - 2026-11-10 - Episode</c> for a daily show), the link goes to TheTVDB,
/// the links field names TheTVDB, Trakt and IMDb; the fields are the same choices as for films (Sonarr's field types
/// are Radarr's), plus the version.
/// </summary>
public static partial class DiscordWebhook
{
    private static DiscordEmbed? SeriesEmbed(DiscordSettings s, DomainEvent domainEvent, string at) => domainEvent switch
    {
        EpisodeGrabbed e => EpisodeGrab(s, e.Series, e.Version, e.Episodes, e.Release, "Episode Grabbed", DiscordColor.Standard, at),
        EpisodeFileImported e => EpisodeImport(s, e, at),
        SeriesAdded e => Show(s, e.Series, "Series Added", DiscordColor.Success, at),

        // Sonarr's SeriesDeleteMessage wording.
        SeriesDeleted e => Show(s, e.Series, e.DeletedFiles ? "Series removed and all files were deleted" : "Series removed, files were not deleted", DiscordColor.Danger, at),
        SeriesVersionDeleted e => ShowEmbed(s, e.Series, null, e.DeletedFiles ? "Version removed and its files were deleted" : "Version removed, files were not deleted", DiscordColor.Danger, at, ShowImage(e.Series, ImageType.Poster, chosen: true), null, Fields(
            ("Version", e.Version.Name, true),
            ("Quality Profile", e.Version.QualityProfile, true))),
        EpisodeFileDeleted e => ShowEmbed(s, e.Series, EpisodeTitle(e.Series, e.Episodes), "Episode Deleted", DiscordColor.Danger, at, null, null, Fields(
            ("Version", e.Version.Name, true),
            ("Reason", e.Reason, true),
            ("File name", Code(e.File.Path), false))),

        // Sonarr's rename embed: the show's title only.
        EpisodeFileRenamed e => new DiscordEmbed(Cut(e.Series.Title, TitleLimit), null, null, null, null, null, null, null, null),
        EpisodeImportFailed { Series: { } series } e => EpisodeImportFailure(s, e, series, at),
        EpisodeDownloadFailed { Series: { } series } e => EpisodeGrab(s, series, e.Version, e.Episodes, e.Release, "Download Failed", DiscordColor.Danger, at, FailedReason(e.Reason, e.Blocklisted, e.SearchRequested)),
        _ => null,
    };

    /// <summary>Sonarr's <c>GetTitle</c>: <c>Show - 1x05x06 - First + Second</c>, a daily show by air date, cut to the title limit.</summary>
    public static string? EpisodeTitle(SeriesRef? series, IReadOnlyList<EpisodeRef> episodes)
    {
        if (series is null)
        {
            return null;
        }

        if (episodes.Count == 0)
        {
            return Cut(series.Title, TitleLimit);
        }

        if (series.Type == SeriesType.Daily)
        {
            var first = episodes[0];
            return Cut($"{series.Title} - {first.AirDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} - {first.Title}", TitleLimit);
        }

        var numbers = string.Concat(episodes.Select(e => $"x{e.EpisodeNumber:00}"));
        return Cut($"{series.Title} - {episodes[0].SeasonNumber}{numbers} - {string.Join(" + ", episodes.Select(e => e.Title))}", TitleLimit);
    }

    private static DiscordEmbed EpisodeGrab(DiscordSettings s, SeriesRef series, SeriesVersionRef? version, List<EpisodeRef> episodes, ReleaseRef release, string description, DiscordColor color, string at, string? reason = null)
    {
        var chosen = s.GrabFields ?? DiscordSettings.DefaultGrabFields;
        var fields = new FieldList<DiscordGrabField>(chosen)
            .Add("Reason", reason)
            .Add(DiscordGrabField.Overview, "Overview", EpisodeOverview(series, episodes))
            .Add(DiscordGrabField.Genres, "Genres", series.Genres is { Count: > 0 } genres ? string.Join(", ", genres.Take(5)) : null)
            .Add(DiscordGrabField.Version, "Version", version?.Name, inline: true)
            .Add(DiscordGrabField.Quality, "Quality", release.Quality, inline: true)
            .Add(DiscordGrabField.Group, "Group", release.ReleaseGroup)
            .Add(DiscordGrabField.Size, "Size", release.Size > 0 ? Bytes(release.Size) : null, inline: true)
            .Add(DiscordGrabField.Links, "Links", ShowLinks(series))
            .Add(DiscordGrabField.Release, "Release", Code(release.Title))
            .Add(DiscordGrabField.Indexer, "Indexer", release.Indexer)
            .Add(DiscordGrabField.CustomFormats, "Custom Formats", Formats(release.CustomFormats))
            .Add(DiscordGrabField.CustomFormatScore, "Custom Format Score", release.CustomFormatScore?.ToString(CultureInfo.InvariantCulture))
            .Add(DiscordGrabField.Tags, "Tags", ShowTags(version))
            .Fields;
        return ShowEmbed(s, series, EpisodeTitle(series, episodes), description, color, at,
            ShowImage(series, ImageType.Poster, chosen.Contains(DiscordGrabField.Poster)), ShowImage(series, ImageType.Fanart, chosen.Contains(DiscordGrabField.Fanart)), fields);
    }

    private static DiscordEmbed EpisodeImport(DiscordSettings s, EpisodeFileImported e, string at)
    {
        var chosen = s.ImportFields ?? DiscordSettings.DefaultImportFields;
        var file = e.File;
        var fields = new FieldList<DiscordImportField>(chosen)
            .Add(DiscordImportField.Overview, "Overview", EpisodeOverview(e.Series, e.Episodes))
            .Add(DiscordImportField.Genres, "Genres", e.Series.Genres is { Count: > 0 } genres ? string.Join(", ", genres.Take(5)) : null)
            .Add(DiscordImportField.Version, "Version", e.Version.Name, inline: true)
            .Add(DiscordImportField.Quality, "Quality", file.Quality, inline: true)
            .Add(DiscordImportField.Codecs, "Codecs", Codecs(file.MediaInfo), inline: true)
            .Add(DiscordImportField.Group, "Group", file.ReleaseGroup)
            .Add(DiscordImportField.Size, "Size", Bytes(file.Size), inline: true)
            .Add(DiscordImportField.Languages, "Languages", Streams(file.MediaInfo?.AudioLanguages))
            .Add(DiscordImportField.Subtitles, "Subtitles", Streams(file.MediaInfo?.Subtitles))
            .Add(DiscordImportField.Links, "Links", ShowLinks(e.Series))
            .Add(DiscordImportField.Release, "Release", Code(file.SceneName ?? e.Release?.Title))
            .Add(DiscordImportField.Tags, "Tags", ShowTags(e.Version))
            .Add(DiscordImportField.CustomFormats, "Custom Formats", Formats(file.CustomFormats))
            .Add(DiscordImportField.CustomFormatScore, "Custom Format Score", file.CustomFormatScore?.ToString(CultureInfo.InvariantCulture))
            .Fields;
        return ShowEmbed(
            s,
            e.Series,
            EpisodeTitle(e.Series, e.Episodes),
            e.IsUpgrade ? "Episode Upgraded" : "Episode Imported",
            e.IsUpgrade ? DiscordColor.Upgrade : DiscordColor.Success,
            at,
            ShowImage(e.Series, ImageType.Poster, chosen.Contains(DiscordImportField.Poster)),
            ShowImage(e.Series, ImageType.Fanart, chosen.Contains(DiscordImportField.Fanart)),
            fields);
    }

    /// <summary>
    /// A season pack's episodes, imported one file at a time and gathered: one embed titled by the season, the
    /// episodes listed, the size summed, and each other field shown when every file agrees on it, "Mixed" when not.
    /// </summary>
    private static DiscordEmbed EpisodesImport(DiscordSettings s, List<EpisodeFileImported> imports)
    {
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

        var chosen = s.ImportFields ?? DiscordSettings.DefaultImportFields;
        var fields = new FieldList<DiscordImportField>(chosen)
            .Add(DiscordImportField.Overview, "Overview", Cut(series.Overview, OverviewLimit + Ellipsis.Length))
            .Add(DiscordImportField.Genres, "Genres", series.Genres is { Count: > 0 } genres ? string.Join(", ", genres.Take(5)) : null)
            .Add(DiscordImportField.Version, "Version", version.Name, inline: true)
            .Add(DiscordImportField.Quality, "Quality", Same(ordered, i => i.File.Quality), inline: true)
            .Add(DiscordImportField.Size, "Size", Bytes(ordered.Sum(i => i.File.Size)), inline: true)
            .Add(DiscordImportField.Codecs, "Codecs", Same(ordered, i => Codecs(i.File.MediaInfo)), inline: true)
            .Add("Episodes", EpisodeLines(series, ordered))
            .Add(DiscordImportField.Group, "Group", Same(ordered, i => i.File.ReleaseGroup))
            .Add(DiscordImportField.Languages, "Languages", Same(ordered, i => Streams(i.File.MediaInfo?.AudioLanguages)))
            .Add(DiscordImportField.Subtitles, "Subtitles", Same(ordered, i => Streams(i.File.MediaInfo?.Subtitles)))
            .Add(DiscordImportField.Links, "Links", ShowLinks(series))
            .Add(DiscordImportField.Release, "Release", Code(Same(ordered, i => i.Release?.Title)))
            .Add(DiscordImportField.Tags, "Tags", ShowTags(version))
            .Add(DiscordImportField.CustomFormats, "Custom Formats", Same(ordered, i => Formats(i.File.CustomFormats)))
            .Add(DiscordImportField.CustomFormatScore, "Custom Format Score", Same(ordered, i => i.File.CustomFormatScore?.ToString(CultureInfo.InvariantCulture)))
            .Fields;
        return ShowEmbed(
            s,
            series,
            SeasonTitle(series, episodes),
            description,
            upgrades == ordered.Count ? DiscordColor.Upgrade : DiscordColor.Success,
            ordered.Max(i => i.OccurredAt).ToString("O", CultureInfo.InvariantCulture),
            ShowImage(series, ImageType.Poster, chosen.Contains(DiscordImportField.Poster)),
            ShowImage(series, ImageType.Fanart, chosen.Contains(DiscordImportField.Fanart)),
            fields);
    }

    /// <summary>
    /// <c>Show - Season 2 (2x01–2x10)</c>, <c>Show - Seasons 1, 2</c> for a pack across seasons, <c>Show - 2026-11-02 to
    /// 2026-11-06</c> for a daily show.
    /// </summary>
    public static string? SeasonTitle(SeriesRef series, IReadOnlyList<EpisodeRef> episodes)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(episodes);
        if (episodes.Count == 0)
        {
            return Cut(series.Title, TitleLimit);
        }

        if (series.Type == SeriesType.Daily && episodes.Where(e => e.AirDate is not null).Select(e => e.AirDate!.Value).Order().ToList() is { Count: > 0 } dates)
        {
            return Cut($"{series.Title} - {dates[0]:yyyy-MM-dd} to {dates[^1]:yyyy-MM-dd}", TitleLimit);
        }

        var seasons = episodes.Select(e => e.SeasonNumber).Distinct().Order().ToList();
        if (seasons.Count > 1)
        {
            return Cut($"{series.Title} - Seasons {string.Join(", ", seasons)}", TitleLimit);
        }

        var numbers = episodes.Select(e => e.EpisodeNumber).Order().ToList();
        var season = seasons[0];
        var name = season == 0 ? "Specials" : $"Season {season}";
        return Cut($"{series.Title} - {name} ({season}x{numbers[0]:00}\u2013{season}x{numbers[^1]:00})", TitleLimit);
    }

    /// <summary>One line per file, as <see cref="EpisodeTitle"/> numbers them; the lines that do not fit become "... and N more".</summary>
    private static string EpisodeLines(SeriesRef series, List<EpisodeFileImported> ordered)
    {
        var lines = ordered.Where(i => i.Episodes.Count > 0).Select(i => series.Type == SeriesType.Daily
                ? $"{i.Episodes[0].AirDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {i.Episodes[0].Title}"
                : $"{i.Episodes[0].SeasonNumber}{string.Concat(i.Episodes.Select(e => $"x{e.EpisodeNumber:00}"))} {string.Join(" + ", i.Episodes.Select(e => e.Title))}")
            .ToList();
        var text = string.Join('\n', lines);
        if (text.Length <= FieldValueLimit)
        {
            return text;
        }

        // Room for the most lines that leave space for the marker, each line cut to a sensible width first.
        var kept = new List<string>();
        var used = 0;
        foreach (var line in lines.Select(l => Cut(l, 120)!))
        {
            var more = $"... and {(lines.Count - kept.Count - 1).ToString(CultureInfo.InvariantCulture)} more";
            if (used + line.Length + 1 + more.Length > FieldValueLimit)
            {
                break;
            }

            kept.Add(line);
            used += line.Length + 1;
        }

        return $"{string.Join('\n', kept)}\n... and {(lines.Count - kept.Count).ToString(CultureInfo.InvariantCulture)} more";
    }

    /// <summary>The value the files that have one share; "Mixed" when they differ; null when none has one.</summary>
    private static string? Same(List<EpisodeFileImported> imports, Func<EpisodeFileImported, string?> value)
    {
        var values = imports.Select(value).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).ToList();
        return values.Count switch
        {
            0 => null,
            1 => values[0],
            _ => "Mixed",
        };
    }

    private static DiscordEmbed EpisodeImportFailure(DiscordSettings s, EpisodeImportFailed e, SeriesRef series, string at)
    {
        var chosen = s.ManualInteractionFields ?? DiscordSettings.DefaultManualInteractionFields;
        var fields = new FieldList<DiscordManualInteractionField>(chosen)
            .Add("Reason", e.Reason)
            .Add(DiscordManualInteractionField.Overview, "Overview", EpisodeOverview(series, e.Episodes))
            .Add(DiscordManualInteractionField.Version, "Version", e.Version?.Name, inline: true)
            .Add(DiscordManualInteractionField.Quality, "Quality", e.Release.Quality, inline: true)
            .Add(DiscordManualInteractionField.Size, "Size", e.Release.Size > 0 ? Bytes(e.Release.Size) : null, inline: true)
            .Add(DiscordManualInteractionField.Links, "Links", ShowLinks(series))
            .Add(DiscordManualInteractionField.DownloadTitle, "Download", Code(e.Release.Title))
            .Add(DiscordManualInteractionField.Tags, "Tags", ShowTags(e.Version))
            .Fields;
        return ShowEmbed(s, series, EpisodeTitle(series, e.Episodes), "Import Failed", DiscordColor.Warning, at,
            ShowImage(series, ImageType.Poster, chosen.Contains(DiscordManualInteractionField.Poster)), ShowImage(series, ImageType.Fanart, chosen.Contains(DiscordManualInteractionField.Fanart)), fields);
    }

    /// <summary>Added and deleted shows: the links, and the poster and fanart when the import fields have them, like Sonarr.</summary>
    private static DiscordEmbed Show(DiscordSettings s, SeriesRef series, string description, DiscordColor color, string at)
    {
        var chosen = s.ImportFields ?? DiscordSettings.DefaultImportFields;
        return ShowEmbed(s, series, Cut(series.Title, TitleLimit), description, color, at,
            ShowImage(series, ImageType.Poster, chosen.Contains(DiscordImportField.Poster)), ShowImage(series, ImageType.Fanart, chosen.Contains(DiscordImportField.Fanart)),
            Fields(("Links", ShowLinks(series), false)));
    }

    private static DiscordEmbed ShowEmbed(DiscordSettings s, SeriesRef series, string? title, string description, DiscordColor color, string at, DiscordImage? thumbnail, DiscordImage? image, List<DiscordField>? fields) => new(
        title ?? Cut(series.Title, TitleLimit),
        description,
        series.TvdbId is > 0 ? $"http://thetvdb.com/?tab=series&id={series.TvdbId}" : null,
        (int)color,
        new DiscordAuthor(s.Author ?? InstanceName),
        thumbnail,
        image,
        at,
        fields);

    /// <summary>Sonarr shows the first episode's overview (cut like Radarr's), else the show's.</summary>
    private static string? EpisodeOverview(SeriesRef series, IReadOnlyList<EpisodeRef> episodes) =>
        Cut(episodes.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Overview))?.Overview ?? series.Overview, OverviewLimit + Ellipsis.Length);

    /// <summary>Sonarr's links: TheTVDB and Trakt by the TVDB id, IMDb when known.</summary>
    private static string? ShowLinks(SeriesRef? series)
    {
        if (series is null)
        {
            return null;
        }

        var links = new List<string>();
        if (series.TvdbId is > 0)
        {
            links.Add($"[The TVDB](https://thetvdb.com/?tab=series&id={series.TvdbId})");
            links.Add($"[Trakt](https://trakt.tv/search/tvdb/{series.TvdbId}?id_type=show)");
        }

        if (!string.IsNullOrWhiteSpace(series.ImdbId))
        {
            links.Add($"[IMDB](https://imdb.com/title/{series.ImdbId}/)");
        }

        return links.Count == 0 ? null : string.Join(" / ", links);
    }

    private static string? ShowTags(SeriesVersionRef? version) =>
        version?.Tags is { Count: > 0 } tags ? string.Join(", ", tags.Select(t => t.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Order(StringComparer.Ordinal).Take(5)) : null;

    private static DiscordImage? ShowImage(SeriesRef series, ImageType type, bool chosen) =>
        chosen
        && series.Images?.FirstOrDefault(i => i.CoverType == type)?.RemoteUrl is { } url
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? new DiscordImage(url)
            : null;

    private static string FailedReason(string reason, bool blocklisted, bool searching)
    {
        var followUp = (blocklisted, searching) switch
        {
            (true, true) => "Blocklisted, searching for another release.",
            (true, false) => "Blocklisted.",
            (false, true) => "Searching for another release.",
            _ => null,
        };
        return followUp is null ? reason : $"{reason}\n{followUp}";
    }
}
