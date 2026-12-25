using System.Data;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bigarr.Api.Features.MediaChecks;

/// <summary>
/// Checks over the media info the library already holds (Sonarr's or Radarr's at import, then ffprobe's): seasons whose
/// episodes mix codecs or release groups, series whose seasons are in different codecs, and recent popular films still
/// in H.264, seasons missing an episode between two they have. Computed on each request, nothing stored. Specials (season 0) are left aside: they come from anywhere.
/// A file whose codec is not known yet is not judged by the codec checks; one without a release group never makes a
/// season mixed on its own, it is only shown beside the groups that do.
/// </summary>
public sealed class MediaChecksService(BigarrDbContext db, TimeProvider time)
{
    public const int DefaultMinVotes = 1000;

    public const int DefaultYears = 10;

    private static readonly string VideoCodecPath = JsonFunctions.PathOf(nameof(MediaInfo.VideoCodec));

    /// <summary>The codec family the comparison uses: x264 and h264 are the same codec, so are x265 and h265.</summary>
    public static string? CodecFamily(string? codec) => codec?.ToLowerInvariant() switch
    {
        null or "" => null,
        "x264" or "h264" or "avc" => "h264",
        "x265" or "h265" or "hevc" => "h265",
        _ => codec,
    };

    /// <summary>Seasons whose episodes are not all in the same codec family.</summary>
    public async Task<SeasonCodecMixListResponse> SeasonCodecsAsync(CancellationToken ct)
    {
        await using var snapshot = await SnapshotAsync(ct);
        var files = await FilesAsync(ct);
        var mixed = files
            .Where(f => f.Codec is not null)
            .GroupBy(f => (f.VersionId, f.SeasonNumber))
            .Where(g => g.Select(f => f.Codec).Distinct(StringComparer.Ordinal).Count() > 1)
            .ToList();
        var episodes = await EpisodesAsync(mixed.SelectMany(g => g), ct);

        var series = await SeriesAsync(mixed.Select(s => s.Key.VersionId), orderNumbers: true, ct);
        var items = mixed
            .Select(g => new SeasonMixResponse(series[g.Key.VersionId], g.Key.SeasonNumber, Buckets(g, f => f.Codec, StringComparer.Ordinal, episodes)))
            .OrderBy(i => i.Series, SeriesOrder.Instance).ThenBy(i => i.SeasonNumber)
            .ToList();
        return new SeasonCodecMixListResponse(items, files.Count(f => f.Codec is null));
    }

    /// <summary>Seasons whose episodes come from more than one known release group.</summary>
    public async Task<SeasonGroupMixListResponse> SeasonGroupsAsync(CancellationToken ct)
    {
        await using var snapshot = await SnapshotAsync(ct);
        var files = await FilesAsync(ct);
        var mixed = files
            .GroupBy(f => (f.VersionId, f.SeasonNumber))
            .Where(g => g.Select(f => f.ReleaseGroup).Where(v => v is { Length: > 0 }).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .ToList();
        var episodes = await EpisodesAsync(mixed.SelectMany(g => g), ct);

        var series = await SeriesAsync(mixed.Select(s => s.Key.VersionId), orderNumbers: true, ct);
        var items = mixed
            .Select(g => new SeasonMixResponse(series[g.Key.VersionId], g.Key.SeasonNumber, Buckets(g, f => f.ReleaseGroup, StringComparer.OrdinalIgnoreCase, episodes)))
            .OrderBy(i => i.Series, SeriesOrder.Instance).ThenBy(i => i.SeasonNumber)
            .ToList();
        return new SeasonGroupMixListResponse(items);
    }

    /// <summary>Series versions whose seasons are not mainly in the same codec family, say one season in HEVC and the next in H.264.</summary>
    public async Task<SeriesCodecMixListResponse> SeriesCodecsAsync(CancellationToken ct)
    {
        await using var snapshot = await SnapshotAsync(ct);
        var files = await FilesAsync(ct);
        var mixed = files
            .Where(f => f.Codec is not null)
            .GroupBy(f => f.VersionId)
            .Where(v => v.GroupBy(f => f.SeasonNumber).Select(MainCodec).Distinct(StringComparer.Ordinal).Count() > 1)
            .ToList();
        var episodes = await EpisodesAsync(mixed.SelectMany(v => v), ct);

        var series = await SeriesAsync(mixed.Select(v => v.Key), orderNumbers: true, ct);
        var items = mixed
            .Select(v => new SeriesCodecMixResponse(series[v.Key], v
                .GroupBy(f => f.SeasonNumber)
                .OrderBy(s => s.Key)
                .Select(s => new SeasonCodecsResponse(s.Key, Buckets(s, f => f.Codec, StringComparer.Ordinal, episodes)))
                .ToList()))
            .OrderBy(i => i.Series, SeriesOrder.Instance)
            .ToList();
        return new SeriesCodecMixListResponse(items, files.Count(f => f.Codec is null));
    }

    /// <summary>
    /// Seasons with holes: an episode with no file while an earlier and a later episode of the same season have one,
    /// say E01–E03 and E05–E07 but no E04. Missing episodes at the end (not aired or not grabbed yet) or at the start
    /// are not holes. An episode in the middle with a download under way still counts: it has no file yet.
    /// </summary>
    public async Task<SeasonGapListResponse> SeasonGapsAsync(CancellationToken ct)
    {
        var rows = await db.EpisodeTargets.AsNoTracking()
            .Where(t => t.Episode.SeasonNumber > 0)
            .Select(t => new { t.VersionId, t.Episode.SeasonNumber, t.EpisodeId, t.Episode.EpisodeNumber, t.Episode.Title, t.Monitored, HasFile = t.EpisodeFileId != null })
            .ToListAsync(ct);

        var gaps = rows
            .GroupBy(r => (r.VersionId, r.SeasonNumber))
            .Select(season =>
            {
                var present = season.Where(r => r.HasFile).Select(r => r.EpisodeNumber).Distinct().Order().ToList();
                if (present.Count < 2)
                {
                    return (season.Key, Missing: new List<MissingEpisodeResponse>(), Present: present);
                }

                var (first, last) = (present[0], present[^1]);
                var missing = season
                    .Where(r => !r.HasFile && r.EpisodeNumber > first && r.EpisodeNumber < last && !present.Contains(r.EpisodeNumber))
                    .OrderBy(r => r.EpisodeNumber).ThenBy(r => r.EpisodeId)
                    .Select(r => new MissingEpisodeResponse(r.EpisodeId, r.EpisodeNumber, r.Title, r.Monitored))
                    .ToList();
                return (season.Key, Missing: missing, Present: present);
            })
            .Where(s => s.Missing.Count > 0)
            .ToList();

        var series = await SeriesAsync(gaps.Select(g => g.Key.VersionId), orderNumbers: false, ct);
        var items = gaps
            .Select(g => new SeasonGapResponse(series[g.Key.VersionId], g.Key.SeasonNumber, g.Missing, g.Present))
            .OrderBy(i => i.Series, SeriesOrder.Instance).ThenBy(i => i.SeasonNumber)
            .ToList();
        return new SeasonGapListResponse(items);
    }

    /// <summary>
    /// Film versions whose file is H.264 although the film came out in the last <paramref name="years"/> years and has at
    /// least <paramref name="minVotes"/> votes on TMDB: a film that recent and that popular almost always has an HEVC release.
    /// The most popular first.
    /// </summary>
    public async Task<PopularH264ListResponse> PopularH264Async(int minVotes, int years, CancellationToken ct)
    {
        minVotes = Math.Max(0, minVotes);
        var sinceYear = time.GetUtcNow().Year - Math.Clamp(years, 0, 200);
        var rows = await db.MovieVersions.AsNoTracking()
            .Where(v => v.File != null && v.Movie.Year >= sinceYear)
            .Select(v => new
            {
                v.MovieId,
                v.Movie.Title,
                v.Movie.SortTitle,
                v.Movie.Year,
                v.Movie.Ratings,
                VersionId = v.Id,
                VersionName = v.Name,
                v.IsDefault,
                v.File!.MediaInfo,
                Quality = v.File.Quality.Name,
                v.File.ReleaseGroup,
                v.File.Size,
            })
            .ToListAsync(ct);

        var kept = rows
            .Where(r => CodecFamily(r.MediaInfo?.VideoCodec) == "h264" && r.Ratings?.Tmdb is { } tmdb && tmdb.Votes >= minVotes)
            .OrderByDescending(r => r.Ratings!.Tmdb!.Votes).ThenBy(r => r.SortTitle, StringComparer.Ordinal).ThenByDescending(r => r.IsDefault).ThenBy(r => r.VersionId)
            .ToList();

        var movieIds = kept.Select(r => r.MovieId).Distinct().ToList();
        var posters = (await db.Movies.AsNoTracking().Where(m => movieIds.Contains(m.Id)).Select(m => new { m.Id, m.Images }).ToListAsync(ct))
            .ToDictionary(m => m.Id, m => m.Images.FirstOrDefault(i => i.Type == ImageType.Poster)?.RemoteUrl);

        var items = kept.Select(r => new PopularH264Response(
                r.MovieId,
                r.Title,
                r.Year,
                posters.GetValueOrDefault(r.MovieId),
                r.VersionId,
                r.VersionName,
                r.MediaInfo!.VideoCodec!,
                r.Quality,
                r.ReleaseGroup,
                r.Size,
                r.Ratings!.Tmdb!.Votes,
                r.Ratings.Tmdb.Value))
            .ToList();
        return new PopularH264ListResponse(items, minVotes, sinceYear);
    }

    /// <summary>The files sharing a value, the largest group first (ties by value); each with the episodes it holds.</summary>
    private static List<MediaCheckBucket> Buckets(IEnumerable<FileRow> files, Func<FileRow, string?> value, StringComparer comparer, ILookup<int, FileEpisode> episodes) =>
        files
            .GroupBy(f => value(f) is { Length: > 0 } v ? v : null, comparer)
            .Select(g => new MediaCheckBucket(
                g.Key is null ? null : g.GroupBy(f => value(f)!, StringComparer.Ordinal).OrderByDescending(n => n.Count()).ThenBy(n => n.Key, StringComparer.Ordinal).First().Key,
                g.Count(),
                g.SelectMany(f => episodes[f.Id]).Select(e => e.Number).Distinct().Order().ToList(),
                g.SelectMany(f => episodes[f.Id]).DistinctBy(e => e.Id).OrderBy(e => e.Number).ThenBy(e => e.Id).Select(e => e.Id).ToList()))
            .OrderByDescending(b => b.Files).ThenBy(b => b.Value is null).ThenBy(b => b.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// One state of the library for every query of a check: a file replaced meanwhile would show without its episodes.
    /// This level is how Microsoft.Data.Sqlite opens a transaction that only reads (<c>BEGIN DEFERRED</c>), and it
    /// never shows uncommitted data here; the default level would take the write lock.
    /// </summary>
    private Task<IDbContextTransaction> SnapshotAsync(CancellationToken ct) => db.Database.BeginTransactionAsync(IsolationLevel.ReadUncommitted, ct);

    /// <summary>The codec most of a season's files are in: the value of the first of its <see cref="Buckets"/>.</summary>
    private static string? MainCodec(IEnumerable<FileRow> season) =>
        season.GroupBy(f => f.Codec, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).First().Key;

    /// <summary>
    /// Every episode file outside the specials with its codec family, by the season on screen: that of the series' other
    /// order when it uses one ("Align season" works on it), where a file of an episode the order lacks is left out.
    /// The episodes are read apart (<see cref="EpisodesAsync"/>), for the seasons a check lists only. SQLite takes the
    /// codec out of the media info, which would otherwise be parsed whole for every file. By id, which decides between
    /// codecs that differ only in case.
    /// </summary>
    private async Task<List<FileRow>> FilesAsync(CancellationToken ct)
    {
        var rows = await db.EpisodeFiles.AsNoTracking()
            .Where(f => f.SeasonNumber > 0 || f.Version.Series.Ordering != EpisodeOrder.Tvdb)
            .OrderBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
                f.VersionId,
                f.SeasonNumber,
                f.Version.Series.Ordering,
                VideoCodec = JsonFunctions.JsonExtract((string?)(object?)f.MediaInfo, VideoCodecPath),
                f.ReleaseGroup,
            })
            .ToListAsync(ct);

        var orderSeasons = rows.Exists(r => r.Ordering != EpisodeOrder.Tvdb) ? await OrderSeasonsAsync(ct) : [];
        return rows
            .Select(r => new FileRow(
                r.Id,
                r.VersionId,
                r.Ordering == EpisodeOrder.Tvdb ? r.SeasonNumber : orderSeasons.GetValueOrDefault(r.Id, -1),
                r.Ordering != EpisodeOrder.Tvdb,
                CodecFamily(r.VideoCodec),
                r.ReleaseGroup?.Trim()))
            .Where(f => f.SeasonNumber > 0)
            .ToList();
    }

    /// <summary>The season of each file of the series using another order: the first one its episodes have there.</summary>
    private Task<Dictionary<int, int>> OrderSeasonsAsync(CancellationToken ct) =>
        db.EpisodeTargets.AsNoTracking()
            .Where(t => t.EpisodeFileId != null && t.Version.Series.Ordering != EpisodeOrder.Tvdb && t.Episode.OrderSeasonNumber != null && t.Episode.OrderEpisodeNumber != null)
            .GroupBy(t => t.EpisodeFileId!.Value)
            .Select(g => new { FileId = g.Key, Season = g.Min(t => t.Episode.OrderSeasonNumber!.Value) })
            .ToDictionaryAsync(f => f.FileId, f => f.Season, ct);

    /// <summary>The episodes these files hold, by file, with the numbers of the season <see cref="FilesAsync"/> gave it.</summary>
    private async Task<ILookup<int, FileEpisode>> EpisodesAsync(IEnumerable<FileRow> files, CancellationToken ct)
    {
        var byId = files.ToDictionary(f => f.Id);
        var ids = byId.Keys.ToList();

        // One JSON parameter: a library can have more mixed files than SQLite takes parameters.
        var rows = ids.Count == 0
            ? []
            : await db.EpisodeTargets.AsNoTracking()
                .Where(t => EF.Parameter(ids).Contains(t.EpisodeFileId!.Value))
                .Select(t => new { FileId = t.EpisodeFileId!.Value, t.EpisodeId, t.Episode.EpisodeNumber, t.Episode.OrderSeasonNumber, t.Episode.OrderEpisodeNumber })
                .ToListAsync(ct);
        return rows
            .Where(r => byId[r.FileId] is var file && (!file.OtherOrder || (r.OrderSeasonNumber == file.SeasonNumber && r.OrderEpisodeNumber is not null)))
            .ToLookup(r => r.FileId, r => new FileEpisode(r.EpisodeId, byId[r.FileId].OtherOrder ? r.OrderEpisodeNumber!.Value : r.EpisodeNumber));
    }

    /// <param name="orderNumbers">The check lists seasons by the series' order (<see cref="FilesAsync"/>), not always by TVDB's.</param>
    private async Task<Dictionary<int, MediaCheckSeries>> SeriesAsync(IEnumerable<int> versionIds, bool orderNumbers, CancellationToken ct)
    {
        var ids = versionIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.SeriesVersions.AsNoTracking()
            .Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.SeriesId, v.Series.Title, v.Series.SortTitle, v.Series.Year, v.Series.Images, v.Name, v.Series.Ordering })
            .ToListAsync(ct);
        return rows.ToDictionary(
            r => r.Id,
            r => new MediaCheckSeries(r.SeriesId, r.Title, r.Year, r.Images.FirstOrDefault(i => i.Type == ImageType.Poster)?.RemoteUrl, r.Id, r.Name, orderNumbers && r.Ordering != EpisodeOrder.Tvdb) { SortTitle = r.SortTitle });
    }

    private sealed record FileRow(int Id, int VersionId, int SeasonNumber, bool OtherOrder, string? Codec, string? ReleaseGroup);

    private sealed record FileEpisode(int Id, int Number);

    /// <summary>By title, then year, then version: the order the libraries list shows in.</summary>
    private sealed class SeriesOrder : IComparer<MediaCheckSeries>
    {
        public static readonly SeriesOrder Instance = new();

        public int Compare(MediaCheckSeries? x, MediaCheckSeries? y)
        {
            if (x is null || y is null)
            {
                return x is null ? (y is null ? 0 : -1) : 1;
            }

            var byTitle = string.Compare(x.SortTitle, y.SortTitle, StringComparison.Ordinal);
            if (byTitle != 0)
            {
                return byTitle;
            }

            var byYear = Nullable.Compare(x.Year, y.Year);
            return byYear != 0 ? byYear : x.VersionId.CompareTo(y.VersionId);
        }
    }
}
