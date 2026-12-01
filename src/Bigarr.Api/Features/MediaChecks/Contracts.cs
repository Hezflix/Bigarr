namespace Bigarr.Api.Features.MediaChecks;

/// <summary>The series version a line is about: each version has its own folder and files, so it is checked on its own.</summary>
/// <param name="OrderSeasons">The seasons and episode numbers listed are those of the series' other order (it uses one), not TVDB's.</param>
public sealed record MediaCheckSeries(int SeriesId, string Title, int? Year, string? PosterUrl, int VersionId, string VersionName, bool OrderSeasons = false)
{
    /// <summary>Orders the lists; not sent.</summary>
    internal string SortTitle { get; init; } = string.Empty;
}

/// <summary>
/// The files of a season that share one value (a codec family, or a release group). The largest bucket comes first:
/// it is what the season mostly is, the others are the odd ones out.
/// </summary>
/// <param name="Value">The codec family (<c>h264</c>, <c>h265</c>, <c>AV1</c>…) or the release group; null for files whose release group is unknown.</param>
/// <param name="Episodes">The episode numbers these files hold, in order.</param>
/// <param name="EpisodeIds">The same episodes' ids, in the same order: what a search of one of them sends.</param>
public sealed record MediaCheckBucket(string? Value, int Files, List<int> Episodes, List<int> EpisodeIds);

/// <summary>A season whose files do not all share the same value.</summary>
public sealed record SeasonMixResponse(MediaCheckSeries Series, int SeasonNumber, List<MediaCheckBucket> Buckets);

/// <summary>A season's codecs, its main one first.</summary>
public sealed record SeasonCodecsResponse(int SeasonNumber, List<MediaCheckBucket> Codecs);

/// <summary>A series version whose seasons are not mainly in the same codec: every season with a file is listed.</summary>
public sealed record SeriesCodecMixResponse(MediaCheckSeries Series, List<SeasonCodecsResponse> Seasons);

/// <param name="FilesWithoutMediaInfo">Episode files (specials left aside) whose codec is not known yet: the codec checks cannot judge them.</param>
public sealed record SeasonCodecMixListResponse(List<SeasonMixResponse> Items, int FilesWithoutMediaInfo);

public sealed record SeasonGroupMixListResponse(List<SeasonMixResponse> Items);

public sealed record SeriesCodecMixListResponse(List<SeriesCodecMixResponse> Items, int FilesWithoutMediaInfo);

/// <summary>An episode a season is missing although episodes after it have a file.</summary>
/// <param name="Monitored">An unmonitored one is never searched by itself: it was probably left out on purpose, or forgotten.</param>
public sealed record MissingEpisodeResponse(int EpisodeId, int EpisodeNumber, string Title, bool Monitored);

/// <summary>A season with holes: episodes without a file between the first and the last episode that has one.</summary>
/// <param name="Present">The episode numbers that have a file, in order.</param>
public sealed record SeasonGapResponse(MediaCheckSeries Series, int SeasonNumber, List<MissingEpisodeResponse> Missing, List<int> Present);

public sealed record SeasonGapListResponse(List<SeasonGapResponse> Items);

/// <summary>A film version whose file is H.264 although the film is recent and popular: an HEVC release likely exists.</summary>
/// <param name="Codec">As the media info names it: <c>x264</c> or <c>h264</c>.</param>
/// <param name="TmdbVotes">TMDB's vote count, the popularity measure.</param>
public sealed record PopularH264Response(
    int MovieId,
    string Title,
    int? Year,
    string? PosterUrl,
    int VersionId,
    string VersionName,
    string Codec,
    string? Quality,
    string? ReleaseGroup,
    long Size,
    int TmdbVotes,
    double TmdbRating);

/// <param name="SinceYear">The oldest release year the list kept.</param>
public sealed record PopularH264ListResponse(List<PopularH264Response> Items, int MinVotes, int SinceYear);
