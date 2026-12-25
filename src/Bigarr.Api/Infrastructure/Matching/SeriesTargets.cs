using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Shadow;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Infrastructure.Tv;
using Bigarr.Decision;
using Bigarr.Decision.CustomFormats;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Shadow;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Matching;

/// <summary>
/// One series as the decision engine sees it: every version with its (version, episode) targets, each target's file
/// (or, in shadow mode, its latest pick), blocklist and active grab. <see cref="ContextsFor"/> turns the episodes a
/// release covers into one target context per version (the engine never sees a <c>Series</c>).
/// </summary>
public sealed class SeriesTargets
{
    private readonly Dictionary<(int VersionId, int EpisodeId), EpisodeSlot> _slots;
    private readonly ILookup<int, BlocklistEntry> _blocklist;
    private readonly IReadOnlyDictionary<int, QualityDefinition> _definitions;
    private readonly IReadOnlyDictionary<int, string> _formatNames;
    private readonly DateTime _now;
    private readonly Bigarr.Domain.Library.MediaManagementConfig _media;

    internal SeriesTargets(
        Series series,
        IReadOnlyList<SceneAlias> sceneNames,
        Dictionary<(int VersionId, int EpisodeId), EpisodeSlot> slots,
        ILookup<int, BlocklistEntry> blocklist,
        IReadOnlyDictionary<int, QualityDefinition> definitions,
        IReadOnlyDictionary<int, string> formatNames,
        DateTime now,
        Bigarr.Domain.Library.MediaManagementConfig? media = null,
        IReadOnlyDictionary<int, string>? filmOwned = null)
    {
        FilmOwned = filmOwned ?? new Dictionary<int, string>();
        _media = media ?? Bigarr.Domain.Library.MediaManagementConfig.Default();
        Series = series;
        SceneNames = sceneNames;
        _slots = slots;
        _blocklist = blocklist;
        _definitions = definitions;
        _formatNames = formatNames;
        _now = now;
        Episodes = series.Episodes.ToList();
        Mappable = MappableSeries.From(series);
        FirstSeasonNumber = Episodes.Where(e => e.SeasonNumber > 0).Select(e => (int?)e.SeasonNumber).Min();
        var pilot = Episodes.Where(e => e.SeasonNumber == FirstSeasonNumber).OrderBy(e => e.EpisodeNumber).FirstOrDefault();
        PilotAirDateUtc = pilot?.AirDateUtc ?? pilot?.AirDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        _majorityGroups = slots.Values
            .GroupBy(s => ((EpisodeTarget)s.Target).VersionId)
            .ToDictionary(v => v.Key, v => GroupsOf(v));
        _pinnedGroups = series.Versions.ToDictionary(
            v => v.Id,
            v => (IReadOnlyDictionary<int, string>)AlignmentSettings(v)
                .Where(s => s.SeasonNumber > 0 && !string.IsNullOrWhiteSpace(s.Pinned))
                .ToDictionary(s => s.SeasonNumber, s => s.Pinned!.Trim()));
        _seasonGroups = series.Versions.ToDictionary(
            v => v.Id,
            v => (IReadOnlyDictionary<int, string>)MajorityGroupsOf(v.Id)
                .Concat(PinnedGroupsOf(v.Id))
                .GroupBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Last().Value));
    }

    private readonly Dictionary<int, IReadOnlyDictionary<int, string>> _majorityGroups;
    private readonly Dictionary<int, IReadOnlyDictionary<int, string>> _pinnedGroups;
    private readonly Dictionary<int, IReadOnlyDictionary<int, string>> _seasonGroups;

    /// <summary>
    /// The version's group of each season: the group the user pinned, else the one with the most files
    /// (<see cref="SeasonGroups"/>), from what stands in each slot: a file on disk counts once however many episodes it
    /// holds; a shadow pick counts once per episode (a pack becomes a file per episode).
    /// </summary>
    public IReadOnlyDictionary<int, string> SeasonGroupsOf(int versionId) =>
        _seasonGroups.GetValueOrDefault(versionId) ?? new Dictionary<int, string>();

    /// <summary>The group with the most files of each season, pins aside.</summary>
    public IReadOnlyDictionary<int, string> MajorityGroupsOf(int versionId) =>
        _majorityGroups.GetValueOrDefault(versionId) ?? new Dictionary<int, string>();

    /// <summary>The groups the user pinned, by season.</summary>
    public IReadOnlyDictionary<int, string> PinnedGroupsOf(int versionId) =>
        _pinnedGroups.GetValueOrDefault(versionId) ?? new Dictionary<int, string>();

    /// <summary>
    /// The slots of one season of a version (<see cref="EpisodeSlot.GroupSeason"/>: the series' other order's when it uses
    /// one), in episode order (film-owned specials have none).
    /// </summary>
    public List<EpisodeSlot> SeasonSlots(int versionId, int seasonNumber) =>
        _slots.Values.Where(s => ((EpisodeTarget)s.Target).VersionId == versionId && s.GroupSeason == seasonNumber)
            .OrderBy(s => s.SeasonNumber).ThenBy(s => s.EpisodeNumber).ToList();

    /// <summary>
    /// The "Align season" settings of a version, by the season they apply to: TVDB's seasons, or the seasons of the
    /// series' other order when it uses one.
    /// </summary>
    private IEnumerable<(int SeasonNumber, bool Keep, string? Pinned)> AlignmentSettings(SeriesVersion version) =>
        Series.Ordering == EpisodeOrder.Tvdb
            ? version.Seasons.Where(s => s.Season is not null).Select(s => (s.Season.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup))
            : version.OrderSeasons.Select(s => (s.SeasonNumber, s.KeepReleaseGroups, s.PinnedReleaseGroup));

    /// <summary>The release group of each file of the slots, as <see cref="SeasonGroups.Of"/> counts them.</summary>
    public static IEnumerable<string?> FileGroups(IEnumerable<EpisodeSlot> slots) =>
        slots.Where(s => s.File is not null)
            .GroupBy(s => s.File!.IsPick ? $"pick:{s.EpisodeId}" : $"file:{((EpisodeTarget)s.Target).EpisodeFileId}", StringComparer.Ordinal)
            .Select(f => f.First().File!.ReleaseGroup);

    private static IReadOnlyDictionary<int, string> GroupsOf(IEnumerable<EpisodeSlot> slots)
    {
        var groups = new Dictionary<int, string>();
        foreach (var season in slots.Where(s => s.File is not null && s.GroupSeason > 0).GroupBy(s => s.GroupSeason))
        {
            if (SeasonGroups.Of(season.Key, FileGroups(season)) is { } group)
            {
                groups[season.Key] = group;
            }
        }

        return groups;
    }

    public int? FirstSeasonNumber { get; }

    /// <summary>
    /// Specials linked to a film of the library (S8), by episode id, with the film's title: the film engine owns them,
    /// so they have no slot here and no release is ever attributed to them on the series side.
    /// </summary>
    public IReadOnlyDictionary<int, string> FilmOwned { get; }

    public DateTime? PilotAirDateUtc { get; }

    /// <summary>The show with its versions, without their targets nor files: <see cref="Slot"/> has those.</summary>
    public Series Series { get; }

    public IReadOnlyList<Episode> Episodes { get; }

    public MappableSeries Mappable { get; }

    /// <summary>XEM scene names of the show: query titles and lookup keys.</summary>
    public IReadOnlyList<SceneAlias> SceneNames { get; }

    public IEnumerable<SeriesVersion> Versions => Series.Versions.OrderByDescending(v => v.IsDefault).ThenBy(v => v.Id);

    public IndexedSeries Indexed => new(
        Series.Id,
        Series.TvdbId,
        Series.Title,
        Series.Year,
        new[] { Series.OriginalTitle }.Concat(Series.AlternativeTitles.Select(a => a.Title)).OfType<string>().ToList(),
        Series.ImdbId);

    public string QualityName(int qualityId) => _definitions.TryGetValue(qualityId, out var definition) ? definition.Name : $"#{qualityId}";

    public EpisodeSlot? Slot(int versionId, int episodeId) => _slots.GetValueOrDefault((versionId, episodeId));

    /// <summary>
    /// One context per version (default first) for the episodes a release covers. A version lacking a target for one
    /// of them (it should not happen: every version has one per episode) is left out.
    /// </summary>
    /// <summary>
    /// The seasons of a version the automatic alignment works on: every season with a group, but those kept as they
    /// are; none while the setting is off.
    /// </summary>
    public IReadOnlySet<int> AutoAlignSeasons(int versionId)
    {
        if (!_media.AlignSeasonGroups || Series.Versions.FirstOrDefault(v => v.Id == versionId) is not { } version)
        {
            return new HashSet<int>();
        }

        var kept = AlignmentSettings(version).Where(s => s.Keep).Select(s => s.SeasonNumber).ToHashSet();
        return SeasonGroupsOf(versionId).Keys.Where(n => !kept.Contains(n)).ToHashSet();
    }

    /// <summary>The automatic alignment setting.</summary>
    public bool AutoAlignEnabled => _media.AlignSeasonGroups;

    /// <summary>"Keep as is" on that season of the version.</summary>
    public bool KeepsReleaseGroups(int versionId, int seasonNumber) =>
        Series.Versions.FirstOrDefault(v => v.Id == versionId) is { } version && AlignmentSettings(version).Any(s => s.Keep && s.SeasonNumber == seasonNumber);

    /// <summary>The automatic alignment gave up on this off-group file (<see cref="SeasonGroups.GaveUp"/>).</summary>
    public bool AlignmentGaveUp(EpisodeSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return slot.File is { } file
            && SeasonGroups.GaveUp(file.DateAdded, _media.AlignSeasonGroupsSince, Bigarr.Domain.Library.MediaManagementConfig.SeasonAlignmentGiveUp, _now);
    }

    /// <summary>When the automatic alignment stops looking for this file's replacement, for the preview.</summary>
    public DateTime? AlignmentGivesUpAt(EpisodeSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.File is not { } file || !_media.AlignSeasonGroups)
        {
            return null;
        }

        var since = _media.AlignSeasonGroupsSince;
        var start = file.DateAdded is { } added && (since is null || added > since) ? added : since ?? _now;
        return start + Bigarr.Domain.Library.MediaManagementConfig.SeasonAlignmentGiveUp;
    }

    /// <param name="align">Seasons an "Align season" search realigns on their group, for <paramref name="versionId"/>: no give-up there.</param>
    public List<TargetContext> ContextsFor(IReadOnlyList<Episode> covered, int? versionId = null, IReadOnlySet<int>? align = null)
    {
        ArgumentNullException.ThrowIfNull(covered);

        var contexts = new List<TargetContext>();
        if (covered.Count == 0)
        {
            return contexts;
        }

        foreach (var version in Versions)
        {
            if (versionId is not null && version.Id != versionId)
            {
                continue;
            }

            var slots = covered.Select(e => Slot(version.Id, e.Id)).ToList();
            if (slots.Any(s => s is null))
            {
                continue;
            }

            var present = slots.Select(s => s!).ToList();
            var manual = versionId is not null ? align ?? new HashSet<int>() : new HashSet<int>();
            var auto = AutoAlignSeasons(version.Id);
            var alignSeasons = manual.Union(auto).ToHashSet();
            var givenUp = present
                .Where(s => auto.Contains(s.GroupSeason) && !manual.Contains(s.GroupSeason) && AlignmentGaveUp(s))
                .Select(s => s.EpisodeId)
                .ToHashSet();
            contexts.Add(new TargetContext(
                present[0].Target,
                version.QualityProfile,
                _definitions,
                null,
                Series.Runtime,
                present.SelectMany(s => _blocklist[s.Target.Id]).ToList(),
                present.Any(s => s.HasActiveGrab),
                true,
                version.IsDefault)
            {
                CustomFormatNames = _formatNames,
                Episodes = new EpisodeCoverage(present, Series.SeriesType == SeriesType.Anime, version.Monitored, Series.Runtime, _now)
                {
                    SeasonPackUpgrade = _media.SeasonPackUpgrade,
                    SeasonPackUpgradeThreshold = _media.SeasonPackUpgradeThreshold,
                    FirstSeasonNumber = FirstSeasonNumber,
                    PilotAirDateUtc = PilotAirDateUtc,
                    SeasonGroups = SeasonGroupsOf(version.Id),
                    AlignSeasons = alignSeasons,
                    AlignGivenUp = givenUp,
                },
            });
        }

        return contexts;
    }
}

/// <summary>
/// Loads <see cref="SeriesTargets"/>: the series graph, blocklist, active grabs and, in shadow mode, the latest pick of
/// each target made before the decision (a pick stands in for the file it would have become, as for films).
/// </summary>
public sealed class SeriesTargetsFactory(BigarrDbContext db, CustomFormatScorer scorer, EpisodeFileFormatMatches matches, IOptions<ShadowOptions> shadow, TimeProvider time)
{
    /// <summary>The shows without their targets, which are read apart.</summary>
    private IQueryable<Series> SeriesGraph() =>
        db.Series.AsNoTracking()
            .Include(s => s.Episodes)
            .Include(s => s.Versions).ThenInclude(v => v.QualityProfile).ThenInclude(p => p.FormatScores)
            .Include(s => s.Versions).ThenInclude(v => v.Seasons).ThenInclude(vs => vs.Season)
            .Include(s => s.Versions).ThenInclude(v => v.OrderSeasons)
            .AsSplitQuery();

    public async Task<SeriesTargets?> LoadAsync(int seriesId, CancellationToken ct)
    {
        var all = await LoadAsync([seriesId], time.GetUtcNow().UtcDateTime, ct);
        return all.GetValueOrDefault(seriesId);
    }

    /// <summary>The files on disk only, never shadow picks: what an import compares a new file with.</summary>
    public async Task<SeriesTargets?> LoadFilesOnlyAsync(int seriesId, CancellationToken ct)
    {
        var all = await LoadAsync([seriesId], time.GetUtcNow().UtcDateTime, ct, withPicks: false);
        return all.GetValueOrDefault(seriesId);
    }

    /// <summary>Every series of the library by title, alias, TVDB id and IMDb id: how a release or a file finds its show.</summary>
    public async Task<SeriesTitleIndex> IndexAsync(CancellationToken ct)
    {
        var series = await IndexedSeriesAsync(null, ct);
        var tvdbIds = series.Where(s => s.TvdbId != null).Select(s => s.TvdbId!.Value).ToList();
        var aliases = await db.SceneNames.AsNoTracking().Where(n => tvdbIds.Contains(n.TvdbId)).ToListAsync(ct);
        return new SeriesTitleIndex(series, aliases.Select(a => new SceneAlias(a.TvdbId, a.Title, a.SceneSeasonNumber)));
    }

    /// <summary>
    /// The index a lookup made for one show uses (a search, the shadow judge): the show with its XEM names, and its
    /// twins, the other library series answering one of its names ("Scrubs" 2001 for "Scrubs" 2026). Without them a
    /// release of the twin would pass for the show; see <see cref="SeriesTitleIndex.FindFor"/>.
    /// </summary>
    public Task<SeriesTitleIndex> IndexForAsync(SeriesTargets targets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return IndexForAsync(db, targets.Indexed, targets.SceneNames, ct);
    }

    /// <inheritdoc cref="IndexForAsync(SeriesTargets, CancellationToken)"/>
    public static async Task<SeriesTitleIndex> IndexForAsync(BigarrDbContext db, IndexedSeries self, IReadOnlyList<SceneAlias> sceneNames, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(self);
        var names = Names(self).ToHashSet(StringComparer.Ordinal);
        var twins = (await IndexedSeriesAsync(db, self.Id, ct)).Where(s => Names(s).Any(names.Contains)).ToList();
        return new SeriesTitleIndex([self, .. twins], sceneNames);

        static IEnumerable<string> Names(IndexedSeries s) => new[] { s.Title }.Concat(s.AlternateTitles).Select(SeriesTitleIndex.Clean).Where(k => k.Length > 0);
    }

    private Task<List<IndexedSeries>> IndexedSeriesAsync(int? exceptId, CancellationToken ct) => IndexedSeriesAsync(db, exceptId, ct);

    private static async Task<List<IndexedSeries>> IndexedSeriesAsync(BigarrDbContext db, int? exceptId, CancellationToken ct)
    {
        var series = await db.Series.AsNoTracking()
            .Where(s => exceptId == null || s.Id != exceptId)
            .Select(s => new { s.Id, s.TvdbId, s.ImdbId, s.Title, s.OriginalTitle, s.Year, s.AlternativeTitles })
            .ToListAsync(ct);
        return series
            .Select(s => new IndexedSeries(s.Id, s.TvdbId, s.Title, s.Year, new[] { s.OriginalTitle }.Concat(s.AlternativeTitles.Select(a => a.Title)).OfType<string>().ToList(), s.ImdbId))
            .ToList();
    }

    /// <param name="asOf">Shadow mode: only picks made before this time stand in for files.</param>
    /// <param name="withPicks">False compares with the files on disk even in shadow mode.</param>
    public async Task<Dictionary<int, SeriesTargets>> LoadAsync(IReadOnlyCollection<int> seriesIds, DateTime asOf, CancellationToken ct, bool withPicks = true)
    {
        var result = new Dictionary<int, SeriesTargets>();
        if (seriesIds.Count == 0)
        {
            return result;
        }

        var series = await SeriesGraph().Where(s => seriesIds.Contains(s.Id)).ToListAsync(ct);
        if (series.Count == 0)
        {
            return result;
        }

        // Each target with its file in one row, so an import meanwhile never makes a file look missing; only the columns
        // the decision reads (the media info of thousands of files was most of the load).
        var showTargets = db.EpisodeTargets.AsNoTracking().Where(t => seriesIds.Contains(t.Version.SeriesId));
        var targets = (await showTargets
                .Select(t => new
                {
                    Target = t,
                    File = t.EpisodeFile == null
                        ? null
                        : new TargetFile(
                            new EpisodeFileRow(
                                t.EpisodeFile.Id,
                                t.EpisodeFile.QualityId,
                                t.EpisodeFile.OriginalReleaseTitle,
                                t.EpisodeFile.RelativePath,
                                t.EpisodeFile.Size,
                                t.EpisodeFile.IndexerFlags,
                                t.EpisodeFile.Languages,
                                t.EpisodeFile.ReleaseGroup,
                                t.Version.Series.Year,
                                t.Version.Series.OriginalLanguage),
                            t.EpisodeFile.Revision.Version,
                            t.EpisodeFile.Revision.Real,
                            t.EpisodeFile.Revision.IsRepack,
                            t.EpisodeFile.DateAdded),
                })
                .ToListAsync(ct))
            .OrderBy(t => t.Target.EpisodeId)
            .ToLookup(t => t.Target.VersionId);

        // A subquery, not a list: an RSS pass covers thousands of targets, and SQLite refuses more than 32,766 parameters.
        var targetIds = showTargets.Select(t => t.Id);
        var definitions = await db.QualityDefinitions.AsNoTracking().ToDictionaryAsync(q => q.Id, ct);
        var blocklist = (await db.Blocklist.AsNoTracking().Where(b => targetIds.Contains(b.TargetId)).ToListAsync(ct)).ToLookup(b => b.TargetId);
        var active = (await db.GrabTargets.AsNoTracking().Where(t => t.Active && targetIds.Contains(t.TargetId)).Select(t => t.TargetId).ToListAsync(ct)).ToHashSet();
        var calculator = await scorer.CalculatorAsync(ct);
        var formatNames = await scorer.NamesAsync(ct);
        var signature = await scorer.SignatureAsync(ct);
        var picks = withPicks && shadow.Value.SeriesInShadow ? await LatestPicksAsync(targetIds, asOf, ct) : [];
        var tvdbIds = series.Where(s => s.TvdbId is not null).Select(s => s.TvdbId!.Value).ToList();
        var sceneNames = (await db.SceneNames.AsNoTracking().Where(n => tvdbIds.Contains(n.TvdbId)).ToListAsync(ct))
            .Select(n => new SceneAlias(n.TvdbId, n.Title, n.SceneSeasonNumber))
            .ToLookup(n => n.TvdbId);
        var now = time.GetUtcNow().UtcDateTime;
        var media = await db.MediaManagement.AsNoTracking().FirstOrDefaultAsync(c => c.Id == Bigarr.Domain.Library.MediaManagementConfig.SingletonId, ct);
        var owned = (await db.SeriesMovieLinks.AsNoTracking().Where(l => seriesIds.Contains(l.SeriesId))
                .Select(l => new { l.SeriesId, l.EpisodeId, l.Movie.Title, l.Movie.Year }).ToListAsync(ct))
            .ToLookup(l => l.SeriesId);

        foreach (var show in series)
        {
            var episodes = show.Episodes.ToDictionary(e => e.Id);
            var filmOwned = owned[show.Id].ToDictionary(l => l.EpisodeId, l => l.Year is { } y ? $"{l.Title} ({y})" : l.Title);
            var slots = new Dictionary<(int, int), EpisodeSlot>();
            foreach (var version in show.Versions)
            {
                // No-tracking loads: link the graph by hand so each target resolves its version's profile.
                var fileEpisodes = targets[version.Id].Where(t => t.File is not null).ToLookup(t => t.File!.Input.Id, t => t.Target.EpisodeId);
                foreach (var row in targets[version.Id])
                {
                    var (target, file) = (row.Target, row.File);
                    target.Version = version;
                    if (!episodes.TryGetValue(target.EpisodeId, out var episode) || filmOwned.ContainsKey(target.EpisodeId))
                    {
                        continue;
                    }

                    target.Episode = episode;
                    ExistingFile? existing = null;
                    if (picks.TryGetValue(target.Id, out var pick) && PickAsFile(pick, show, definitions, calculator) is { } picked)
                    {
                        existing = picked;
                    }
                    else if (file is not null)
                    {
                        existing = new ExistingFile(file.Input.QualityId, file.RevisionVersion, file.RevisionReal, file.IsRepack)
                        {
                            CustomFormatIds = matches.Match(file.Input, definitions.GetValueOrDefault(file.Input.QualityId), calculator, signature),
                            ReleaseGroup = file.Input.ReleaseGroup,
                            DateAdded = file.DateAdded,
                        };
                    }

                    slots[(version.Id, episode.Id)] = new EpisodeSlot(
                        target,
                        episode.Id,
                        episode.SeasonNumber,
                        episode.EpisodeNumber,
                        AirDateUtc(episode),
                        episode.Runtime,
                        existing,
                        active.Contains(target.Id))
                    {
                        FileEpisodeIds = existing is { IsPick: false } && file is not null ? fileEpisodes[file.Input.Id].ToList() : [],
                        GroupSeason = episode.AlignmentSeasonNumber(show.Ordering),
                    };
                }
            }

            result[show.Id] = new SeriesTargets(
                show,
                show.TvdbId is { } tvdb ? sceneNames[tvdb].ToList() : [],
                slots,
                blocklist,
                definitions,
                formatNames,
                now,
                media,
                filmOwned);
        }

        return result;
    }

    private sealed record TargetFile(EpisodeFileRow Input, int RevisionVersion, int RevisionReal, bool IsRepack, DateTime DateAdded);

    /// <summary>Air time in UTC, else midnight of the local air date.</summary>
    private static DateTime? AirDateUtc(Episode episode) =>
        episode.AirDateUtc ?? episode.AirDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    private async Task<Dictionary<int, SeriesShadowPick>> LatestPicksAsync(IQueryable<int> targetIds, DateTime before, CancellationToken ct)
    {
        var rows = await db.SeriesShadowPickEpisodes.AsNoTracking()
            .Where(e => e.TargetId != null && targetIds.Contains(e.TargetId.Value) && e.Pick.PickedAt < before)
            .Select(e => new { TargetId = e.TargetId!.Value, e.Pick })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.TargetId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Pick).OrderByDescending(p => p.PickedAt).ThenByDescending(p => p.Id).First());
    }

    private static ExistingFile? PickAsFile(SeriesShadowPick pick, Series series, IReadOnlyDictionary<int, QualityDefinition> definitions, CustomFormatCalculator calculator)
    {
        if (pick.QualityId is not { } id || id == 0)
        {
            return null;
        }

        var formats = calculator.Match(CustomFormatScorer.EpisodeFileInput(
            pick.ReleaseTitle, pick.ReleaseTitle, pick.Size, pick.IndexerFlags, definitions.GetValueOrDefault(id), pick.Languages, pick.ReleaseGroup, series.Year, series.OriginalLanguage));
        return new ExistingFile(id, pick.RevisionVersion ?? 1, pick.RevisionReal ?? 0, pick.IsRepack)
        {
            CustomFormatIds = formats.Select(f => f.Id).ToList(),
            ReleaseGroup = pick.ReleaseGroup,
            DateAdded = pick.PickedAt,
            IsPick = true,
        };
    }
}
