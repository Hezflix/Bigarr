namespace Bigarr.Domain.Tv;

/// <summary>
/// The episode as a fact, shared by every version of the series: its stable identity is the TVDB episode id (with the
/// TMDB id when known), its numbers are those of the order in use (TVDB). Per-version state (monitored, file, searches)
/// lives on <see cref="EpisodeTarget"/>, so the same episode id can be shown to every version.
/// </summary>
public sealed class Episode
{
    public int Id { get; set; }

    public int SeriesId { get; set; }

    public Series Series { get; set; } = null!;

    public int SeasonId { get; set; }

    public Season Season { get; set; } = null!;

    /// <summary>Stable key across refreshes and orders. Null only for a show TVDB lacks (TMDB alone).</summary>
    public int? TvdbId { get; set; }

    public int? TmdbId { get; set; }

    public int SeasonNumber { get; set; }

    public int EpisodeNumber { get; set; }

    /// <summary>Anime numbering (TVDB's absolute number). Null for specials and shows without one.</summary>
    public int? AbsoluteEpisodeNumber { get; set; }

    /// <summary>Scene numbering from TheXEM (null when XEM has no mapping): how releases number this episode.</summary>
    public int? SceneSeasonNumber { get; set; }

    public int? SceneEpisodeNumber { get; set; }

    public int? SceneAbsoluteEpisodeNumber { get; set; }

    /// <summary>Set by the XEM extrapolation (Sonarr's rule): the scene number is a guess past the mapped range.</summary>
    public bool UnverifiedSceneNumbering { get; set; }

    /// <summary>Local air date as published (Sonarr's <c>airDate</c>); what daily releases are named after.</summary>
    public DateOnly? AirDate { get; set; }

    /// <summary>Air date and time in UTC, from the series' air time and country (Sonarr's <c>airDateUtc</c>).</summary>
    public DateTime? AirDateUtc { get; set; }

    public required string Title { get; set; }

    public string? Overview { get; set; }

    /// <summary>Minutes.</summary>
    public int? Runtime { get; set; }

    /// <summary>Still image (TMDB, else TVDB).</summary>
    public string? ImageUrl { get; set; }

    /// <summary>
    /// Season in the series' alternative order (<see cref="Series.Ordering"/> other than TVDB); null in the TVDB order or
    /// when this episode has no counterpart in the alternative one. Never an identity: display and naming only.
    /// </summary>
    public int? OrderSeasonNumber { get; set; }

    public int? OrderEpisodeNumber { get; set; }

    /// <summary>Running number in the alternative order (regular seasons only); the absolute number of an absolute group.</summary>
    public int? OrderAbsoluteNumber { get; set; }

    // ---- specials that are films (S8) ------------------------------------------------------------------------------

    /// <summary>TVDB's <c>isMovie</c> flag on the episode: the special is a feature film.</summary>
    public bool IsMovie { get; set; }

    /// <summary>TVDB's placement of a special among the regular seasons (<c>airsAfterSeason</c>).</summary>
    public int? AirsAfterSeason { get; set; }

    /// <summary>TVDB's <c>airsBeforeSeason</c> (with <see cref="AirsBeforeEpisode"/> when it airs inside that season).</summary>
    public int? AirsBeforeSeason { get; set; }

    public int? AirsBeforeEpisode { get; set; }

    /// <summary>The film this special is, on TMDB: from TVDB's linked movie, or found by title (<see cref="MovieMatch"/>).</summary>
    public int? MovieTmdbId { get; set; }

    public string? MovieImdbId { get; set; }

    /// <summary>How <see cref="MovieTmdbId"/> was found; <see cref="SpecialMovieMatch.None"/> when it is not a film.</summary>
    public SpecialMovieMatch MovieMatch { get; set; }

    /// <summary>When film detection last looked at this special (null: never, so a candidate found now is new).</summary>
    public DateTime? MovieCheckedAt { get; set; }

    /// <summary>The TMDB film's title and year, read once so the review page can name a film that is not in the library.</summary>
    public string? MovieTitle { get; set; }

    public int? MovieYear { get; set; }

    /// <summary>The user said this candidate is not a film to link: it leaves the suggestions until linked by hand.</summary>
    public DateTime? MovieDismissedAt { get; set; }

    /// <summary>The film of the library this special is, when the user added it (<see cref="SeriesMovieLink"/>).</summary>
    public SeriesMovieLink? MovieLink { get; set; }

    public ICollection<EpisodeTarget> Targets { get; set; } = [];

    /// <summary>The episode has numbers in the alternative order.</summary>
    public bool InOrder => OrderSeasonNumber is not null && OrderEpisodeNumber is not null;

    /// <summary>Season shown and named for <paramref name="ordering"/>: the order's when it has one, else TVDB's.</summary>
    public int DisplaySeasonNumber(EpisodeOrder ordering) => ordering != EpisodeOrder.Tvdb && InOrder ? OrderSeasonNumber!.Value : SeasonNumber;

    public int DisplayEpisodeNumber(EpisodeOrder ordering) => ordering != EpisodeOrder.Tvdb && InOrder ? OrderEpisodeNumber!.Value : EpisodeNumber;

    public int? DisplayAbsoluteNumber(EpisodeOrder ordering) => ordering != EpisodeOrder.Tvdb && InOrder ? OrderAbsoluteNumber ?? AbsoluteEpisodeNumber : AbsoluteEpisodeNumber;

    /// <summary>
    /// The season whose release group this episode's file follows ("Align season"): the season on screen. In another
    /// order an episode it has no counterpart for belongs to none (-1), like a special it never takes a group.
    /// </summary>
    public int AlignmentSeasonNumber(EpisodeOrder ordering) => AlignmentSeasonNumber(ordering, SeasonNumber, OrderSeasonNumber, OrderEpisodeNumber);

    /// <inheritdoc cref="AlignmentSeasonNumber(EpisodeOrder)"/>
    public static int AlignmentSeasonNumber(EpisodeOrder ordering, int seasonNumber, int? orderSeasonNumber, int? orderEpisodeNumber) =>
        ordering == EpisodeOrder.Tvdb ? seasonNumber : orderSeasonNumber is { } season && orderEpisodeNumber is not null ? season : -1;

    public bool IsSpecial => SeasonNumber == 0;

    /// <summary>Aired (or airing) at <paramref name="now"/>. Without a date an episode is not considered aired.</summary>
    public bool HasAired(DateTime now) => AirDateUtc is { } utc ? utc <= now : AirDate is { } date && date.ToDateTime(TimeOnly.MinValue) <= now;
}
