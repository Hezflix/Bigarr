using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Decision;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Search;

/// <param name="Files">Files of the group in the season (a shadow pick counts once per episode).</param>
public sealed record SeasonGroupCount(string Group, int Files);

/// <summary>An episode whose file (or pick) is from another group than the season's: what an alignment replaces.</summary>
/// <param name="GivesUpAt">With the automatic alignment on (and the season not kept): when it stops looking for this one.</param>
/// <param name="GaveUp">The automatic alignment no longer looks for it; "Align season" still does.</param>
public sealed record SeasonAlignmentEpisode(int EpisodeId, string Label, string? Title, string? CurrentGroup, string Quality, bool IsPick, DateTime? GivesUpAt = null, bool GaveUp = false);

/// <summary>
/// The dry run of "Align season": the season's group, how it was found, and the episodes a search would try to replace
/// with that group's release. Nothing is searched or grabbed.
/// </summary>
/// <param name="SeasonGroup">The group the season aligns to (the pinned one, else the one with the most files); null when the season has none, <paramref name="Reason"/> then says why.</param>
public sealed record SeasonAlignmentResponse(
    int SeriesId,
    int VersionId,
    int SeasonNumber,
    string? SeasonGroup,
    string? Reason,
    int MinimumFiles,
    List<SeasonGroupCount> Groups,
    List<SeasonAlignmentEpisode> Episodes,
    /// <summary>The automatic alignment setting (Settings → Media management).</summary>
    bool AutoAlign = false,
    /// <summary>"Keep as is": the automatic alignment leaves this season alone.</summary>
    bool KeepAsIs = false,
    /// <summary>The group with the most files (at least 3, no tie), pins aside; null without one.</summary>
    string? MajorityGroup = null,
    /// <summary>The group the user chose for the season, when set: it wins over <paramref name="MajorityGroup"/>.</summary>
    string? PinnedGroup = null);

/// <summary>"Keep as is" on or off for a season of a version.</summary>
public sealed record SeasonAlignmentKeepRequest(bool KeepAsIs);

/// <summary>Pins the season to a release group present in it; null (or the group with the most files) goes back to following the files.</summary>
public sealed record SeasonAlignmentGroupRequest(string? Group);

/// <param name="Search">The search run for the off-group episodes; null when there was nothing to align.</param>
public sealed record SeasonAlignmentResult(SeasonAlignmentResponse Preview, SeriesAutomaticSearchResult? Search);

/// <summary>A release "Align season" would grab: the grab to send as it is, and what to show of it.</summary>
/// <param name="Grab">The request <c>POST /api/v1/grab</c> takes to grab it, episodes and season group included.</param>
public sealed record SeasonAlignmentPlannedRelease(
    Bigarr.Api.Features.Downloads.GrabRequest Grab,
    string? Quality,
    string? ReleaseGroup,
    int CustomFormatScore,
    List<SeriesEpisodeRef> Episodes,
    string? EpisodesLabel,
    bool FullSeason);

/// <summary>
/// The search "Align season" would run, without grabbing: the release it would take for each episode from another
/// group, and the episodes none would cover. Grabbing the plan sends its releases one by one.
/// </summary>
/// <param name="Search">The dry run's outcome (releases seen, why it stopped); null when there was nothing to align.</param>
public sealed record SeasonAlignmentPlanResponse(
    SeasonAlignmentResponse Preview,
    List<SeasonAlignmentPlannedRelease> Releases,
    List<int> UncoveredEpisodeIds,
    SeriesAutomaticSearchResult? Search);

/// <summary>
/// "Align season": one release group per season, as Sonarr users keep it by hand. The preview names the season's group
/// (<see cref="SeasonGroups"/>) and the episodes from another group; aligning searches those episodes (as a season when
/// there are several, so the group's season pack is welcome) and takes only releases of the season's group, at a
/// quality and custom format score no lower than the file in place.
/// </summary>
public sealed class SeasonAlignmentService(BigarrDbContext db, SeriesTargetsFactory targetsFactory, SeriesAutomaticSearchService search)
{
    public async Task<SeasonAlignmentResponse?> PreviewAsync(int seriesId, int versionId, int seasonNumber, CancellationToken ct)
    {
        var targets = await targetsFactory.LoadAsync(seriesId, ct);
        return targets is null ? null : Preview(targets, versionId, seasonNumber);
    }

    /// <summary>Null when the series or the version is unknown.</summary>
    public static SeasonAlignmentResponse? Preview(SeriesTargets targets, int versionId, int seasonNumber)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Series.Versions.All(v => v.Id != versionId))
        {
            return null;
        }

        var slots = targets.SeasonSlots(versionId, seasonNumber);
        var counts = SeasonGroups.Count(SeriesTargets.FileGroups(slots));
        var group = targets.SeasonGroupsOf(versionId).GetValueOrDefault(seasonNumber);
        var episodes = new List<SeasonAlignmentEpisode>();
        var keep = targets.KeepsReleaseGroups(versionId, seasonNumber);
        var auto = targets.AutoAlignSeasons(versionId).Contains(seasonNumber);
        if (group is not null)
        {
            var shown = targets.Episodes.ToDictionary(e => e.Id);
            var ordering = targets.Series.Ordering;
            episodes = slots
                .Where(s => s.File is { } file && !SeasonGroups.Same(file.ReleaseGroup, group))
                .OrderBy(s => shown.GetValueOrDefault(s.EpisodeId)?.DisplayEpisodeNumber(ordering) ?? s.EpisodeNumber)
                .Select(s => new SeasonAlignmentEpisode(
                    s.EpisodeId,
                    // The numbers on screen: the order's in another order.
                    shown.GetValueOrDefault(s.EpisodeId) is { } e ? $"S{e.DisplaySeasonNumber(ordering):00}E{e.DisplayEpisodeNumber(ordering):00}" : s.Label,
                    shown.GetValueOrDefault(s.EpisodeId)?.Title,
                    string.IsNullOrWhiteSpace(s.File!.ReleaseGroup) ? null : s.File.ReleaseGroup,
                    targets.QualityName(s.File.QualityId),
                    s.File.IsPick,
                    auto ? targets.AlignmentGivesUpAt(s) : null,
                    auto && targets.AlignmentGaveUp(s)))
                .ToList();
        }

        return new SeasonAlignmentResponse(
            targets.Series.Id,
            versionId,
            seasonNumber,
            group,
            group is null ? SeasonGroups.WhyNone(seasonNumber, counts) : null,
            SeasonGroups.MinimumFiles,
            counts.Select(c => new SeasonGroupCount(c.Group, c.Files)).ToList(),
            episodes,
            targets.AutoAlignEnabled,
            keep,
            targets.MajorityGroupsOf(versionId).GetValueOrDefault(seasonNumber),
            targets.PinnedGroupsOf(versionId).GetValueOrDefault(seasonNumber));
    }

    /// <summary>Sets "keep as is" on a season of a version; null when the series, version or season is unknown.</summary>
    public async Task<SeasonAlignmentResponse?> KeepAsync(int seriesId, int versionId, int seasonNumber, bool keep, CancellationToken ct)
    {
        if (await SettingsAsync(seriesId, versionId, seasonNumber, ct) is not { } settings)
        {
            return null;
        }

        settings.Keep(keep);
        await db.SaveChangesAsync(ct);
        return await PreviewAsync(seriesId, versionId, seasonNumber, ct);
    }

    /// <summary>
    /// Where the season's "Align season" settings live: its <see cref="Bigarr.Domain.Tv.SeriesVersionSeason"/> in the
    /// TVDB order, else a <see cref="Bigarr.Domain.Tv.SeriesVersionOrderSeason"/> of the order in use (added on the first
    /// setting). Null when the series, the version or the season is unknown.
    /// </summary>
    private async Task<AlignmentSettings?> SettingsAsync(int seriesId, int versionId, int seasonNumber, CancellationToken ct)
    {
        var ordering = await db.Series.Where(s => s.Id == seriesId).Select(s => (Bigarr.Domain.Tv.EpisodeOrder?)s.Ordering).FirstOrDefaultAsync(ct);
        if (ordering is null || !await db.SeriesVersions.AnyAsync(v => v.Id == versionId && v.SeriesId == seriesId, ct))
        {
            return null;
        }

        if (ordering == Bigarr.Domain.Tv.EpisodeOrder.Tvdb)
        {
            var row = await db.SeriesVersionSeasons
                .FirstOrDefaultAsync(s => s.VersionId == versionId && s.Season.SeasonNumber == seasonNumber, ct);
            return row is null ? null : new AlignmentSettings(k => row.KeepReleaseGroups = k, g => row.PinnedReleaseGroup = g);
        }

        if (!await db.Episodes.AnyAsync(e => e.SeriesId == seriesId && e.OrderSeasonNumber == seasonNumber && e.OrderEpisodeNumber != null, ct))
        {
            return null;
        }

        var order = await db.SeriesVersionOrderSeasons.FirstOrDefaultAsync(s => s.VersionId == versionId && s.SeasonNumber == seasonNumber, ct);
        if (order is null)
        {
            order = new Bigarr.Domain.Tv.SeriesVersionOrderSeason { VersionId = versionId, SeasonNumber = seasonNumber };
            db.SeriesVersionOrderSeasons.Add(order);
        }

        return new AlignmentSettings(k => order.KeepReleaseGroups = k, g => order.PinnedReleaseGroup = g);
    }

    private sealed record AlignmentSettings(Action<bool> Keep, Action<string?> Pin);

    /// <summary>
    /// Pins the season of the version to <paramref name="group"/>, one of the groups of its files (any number of them);
    /// null, or the group with the most files, unpins it. Specials never take a group.
    /// </summary>
    public async Task<Result<SeasonAlignmentResponse>?> PinAsync(int seriesId, int versionId, int seasonNumber, string? group, CancellationToken ct)
    {
        var settings = await SettingsAsync(seriesId, versionId, seasonNumber, ct);
        var targets = settings is null ? null : await targetsFactory.LoadAsync(seriesId, ct);
        if (settings is null || targets is null)
        {
            return null;
        }

        string? pinned = null;
        if (!string.IsNullOrWhiteSpace(group))
        {
            if (seasonNumber <= 0)
            {
                return Failure.Invalid("Specials take no release group", "Each special keeps the group it comes from.");
            }

            var present = SeasonGroups.Count(SeriesTargets.FileGroups(targets.SeasonSlots(versionId, seasonNumber))).Select(c => c.Group).ToList();
            pinned = present.FirstOrDefault(g => SeasonGroups.Same(g, group));
            if (pinned is null)
            {
                return Failure.Invalid("Unknown release group", $"No file of the season comes from {group.Trim()}.");
            }

            // Choosing the group with the most files is following the files: nothing to pin.
            if (SeasonGroups.Same(targets.MajorityGroupsOf(versionId).GetValueOrDefault(seasonNumber), pinned))
            {
                pinned = null;
            }
        }

        settings.Pin(pinned);
        await db.SaveChangesAsync(ct);
        return Result<SeasonAlignmentResponse>.Ok((await PreviewAsync(seriesId, versionId, seasonNumber, ct))!);
    }

    /// <summary>Searches the off-group episodes of the season for its group's release; null when the series or version is unknown.</summary>
    public async Task<SeasonAlignmentResult?> AlignAsync(int seriesId, int versionId, int seasonNumber, CancellationToken ct)
    {
        var preview = await PreviewAsync(seriesId, versionId, seasonNumber, ct);
        if (preview is null)
        {
            return null;
        }

        if (preview.SeasonGroup is null || preview.Episodes.Count == 0)
        {
            return new SeasonAlignmentResult(preview, null);
        }

        var result = await search.SearchEpisodesAsync(versionId, preview.Episodes.Select(e => e.EpisodeId).ToList(), SearchTrigger.User, ct, new HashSet<int> { seasonNumber });
        return new SeasonAlignmentResult(preview, result);
    }

    /// <summary>
    /// The same search as <see cref="AlignAsync"/>, as a dry run: the releases it would grab for the off-group episodes,
    /// nothing grabbed or written. Null when the series or version is unknown.
    /// </summary>
    public async Task<SeasonAlignmentPlanResponse?> PlanAsync(int seriesId, int versionId, int seasonNumber, CancellationToken ct)
    {
        var preview = await PreviewAsync(seriesId, versionId, seasonNumber, ct);
        if (preview is null)
        {
            return null;
        }

        if (preview.SeasonGroup is null || preview.Episodes.Count == 0)
        {
            return new SeasonAlignmentPlanResponse(preview, [], [], null);
        }

        var wanted = preview.Episodes.Select(e => e.EpisodeId).ToList();
        var plan = new List<SeriesPlannedGrab>();
        var result = await search.SearchEpisodesAsync(versionId, wanted, SearchTrigger.User, ct, new HashSet<int> { seasonNumber }, plan);
        var releases = plan.Select(p => new SeasonAlignmentPlannedRelease(
                p.Request,
                p.Judgement.Parsed?.Quality?.Quality?.Name,
                p.Judgement.Parsed?.ReleaseGroup,
                p.Decision.CustomFormatScore,
                p.Judgement.Episodes.Select(e => new SeriesEpisodeRef(e.Id, e.SeasonNumber, e.EpisodeNumber, e.AbsoluteEpisodeNumber, e.Title)).ToList(),
                p.Judgement.Episodes.Count == 0 ? null : SeriesReleaseJudge.Label(p.Judgement.Episodes),
                p.Judgement.Parsed?.FullSeason ?? false))
            .ToList();
        var covered = plan.SelectMany(p => p.Request.EpisodeIds ?? []).ToHashSet();
        return new SeasonAlignmentPlanResponse(preview, releases, wanted.Where(id => !covered.Contains(id)).ToList(), result);
    }
}

/// <summary>
/// The season groups of the files on disk (or the pinned ones), per (version, season), with how many episodes have a file from another
/// group: the series page's summary and the Wanted list read it without loading every series graph. Seasons are the
/// ones alignment works on (<see cref="Bigarr.Domain.Tv.Episode.AlignmentSeasonNumber(Bigarr.Domain.Tv.EpisodeOrder)"/>):
/// TVDB's, or those of the series' other order when it uses one.
/// </summary>
public static class SeasonGroupIndex
{
    public static async Task<Dictionary<(int VersionId, int SeasonNumber), (string? Group, int OffGroup)>> LoadAsync(BigarrDbContext db, IReadOnlyCollection<int>? versionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = (await db.EpisodeTargets.AsNoTracking()
                .Where(t => (versionIds == null || versionIds.Contains(t.VersionId)) && t.EpisodeFileId != null)
                .Select(t => new
                {
                    t.VersionId,
                    t.Version.Series.Ordering,
                    t.Episode.SeasonNumber,
                    t.Episode.OrderSeasonNumber,
                    t.Episode.OrderEpisodeNumber,
                    FileId = t.EpisodeFileId!.Value,
                    t.EpisodeFile!.ReleaseGroup,
                })
                .ToListAsync(ct))
            .Select(r => new
            {
                r.VersionId,
                SeasonNumber = Bigarr.Domain.Tv.Episode.AlignmentSeasonNumber(r.Ordering, r.SeasonNumber, r.OrderSeasonNumber, r.OrderEpisodeNumber),
                r.FileId,
                r.ReleaseGroup,
            })
            .Where(r => r.SeasonNumber > 0)
            .ToList();
        var pins = (await KeptAndPinnedAsync(db, versionIds, ct))
            .Where(s => s.SeasonNumber > 0 && !string.IsNullOrWhiteSpace(s.Pinned))
            .ToDictionary(p => (p.VersionId, p.SeasonNumber), p => p.Pinned!);
        var result = new Dictionary<(int, int), (string?, int)>();
        foreach (var pin in pins)
        {
            result[pin.Key] = (pin.Value, 0);
        }

        foreach (var season in rows.GroupBy(r => (r.VersionId, r.SeasonNumber)))
        {
            var group = pins.GetValueOrDefault(season.Key) ?? SeasonGroups.Of(season.Key.SeasonNumber, season.DistinctBy(r => r.FileId).Select(r => r.ReleaseGroup));
            if (group is not null)
            {
                result[season.Key] = (group, season.Count(r => !SeasonGroups.Same(r.ReleaseGroup, group)));
            }
        }

        return result;
    }

    /// <summary>
    /// The "Align season" settings of the versions, by the season they apply to: the TVDB seasons' of a series in the
    /// TVDB order, the order seasons' of one in another order (the other kind is left out).
    /// </summary>
    public static async Task<List<(int VersionId, int SeasonNumber, bool Keep, string? Pinned)>> KeptAndPinnedAsync(BigarrDbContext db, IReadOnlyCollection<int>? versionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var tvdb = await db.SeriesVersionSeasons.AsNoTracking()
            .Where(s => (versionIds == null || versionIds.Contains(s.VersionId)) && s.Version.Series.Ordering == Bigarr.Domain.Tv.EpisodeOrder.Tvdb
                && (s.KeepReleaseGroups || s.PinnedReleaseGroup != null))
            .Select(s => new { s.VersionId, s.Season.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup })
            .ToListAsync(ct);
        var order = await db.SeriesVersionOrderSeasons.AsNoTracking()
            .Where(s => (versionIds == null || versionIds.Contains(s.VersionId)) && s.Version.Series.Ordering != Bigarr.Domain.Tv.EpisodeOrder.Tvdb
                && (s.KeepReleaseGroups || s.PinnedReleaseGroup != null))
            .Select(s => new { s.VersionId, s.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup })
            .ToListAsync(ct);
        return tvdb.Select(s => (s.VersionId, s.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup))
            .Concat(order.Select(s => (s.VersionId, s.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup)))
            .ToList();
    }

    /// <summary>
    /// Seasons (per version) whose files come from several known release groups: there is a group to choose even when
    /// none has the most files, so the series page offers "Align season" there too.
    /// </summary>
    public static async Task<HashSet<(int VersionId, int SeasonNumber)>> MixedAsync(BigarrDbContext db, IReadOnlyCollection<int> versionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.EpisodeTargets.AsNoTracking()
            .Where(t => versionIds.Contains(t.VersionId) && t.EpisodeFileId != null && t.EpisodeFile!.ReleaseGroup != null && t.EpisodeFile.ReleaseGroup != "")
            .Select(t => new
            {
                t.VersionId,
                t.Version.Series.Ordering,
                t.Episode.SeasonNumber,
                t.Episode.OrderSeasonNumber,
                t.Episode.OrderEpisodeNumber,
                t.EpisodeFile!.ReleaseGroup,
            })
            .ToListAsync(ct);
        return rows
            .Select(r => (r.VersionId, SeasonNumber: Bigarr.Domain.Tv.Episode.AlignmentSeasonNumber(r.Ordering, r.SeasonNumber, r.OrderSeasonNumber, r.OrderEpisodeNumber), Group: r.ReleaseGroup!.Trim()))
            .Where(r => r.SeasonNumber > 0)
            .GroupBy(r => (r.VersionId, r.SeasonNumber))
            .Where(g => g.Select(r => r.Group).Distinct(SeasonGroups.Comparer).Count() > 1)
            .Select(g => g.Key)
            .ToHashSet();
    }
}
