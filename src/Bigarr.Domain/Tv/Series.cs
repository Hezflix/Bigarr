using Bigarr.Domain.Library;
using Bigarr.Domain.Metadata;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Tags;

namespace Bigarr.Domain.Tv;

/// <summary>
/// Identity and metadata cache of a show, like <see cref="Movie"/>: no quality, monitoring, folder or path here.
/// One row per show; what is wanted lives on its <see cref="SeriesVersion"/>s.
/// </summary>
public sealed class Series
{
    public int Id { get; set; }

    /// <summary>The ecosystem's key (releases, Seerr, Sonarr, Torznab <c>tvdbid</c>). Null only for a show TVDB lacks.</summary>
    public int? TvdbId { get; set; }

    public int? TmdbId { get; set; }

    public string? ImdbId { get; set; }

    public required string Title { get; set; }

    public string? OriginalTitle { get; set; }

    public required string SortTitle { get; set; }

    public int? Year { get; set; }

    public string? Overview { get; set; }

    public SeriesStatus Status { get; set; } = SeriesStatus.Continuing;

    public string? Network { get; set; }

    /// <summary>Typical episode length in minutes.</summary>
    public int? Runtime { get; set; }

    /// <summary>Local air time as the provider gives it (<c>21:00</c>), in the time zone of the network (<see cref="AirTimes"/>).</summary>
    public string? AirTime { get; set; }

    /// <summary>ISO 3166-1 alpha-2, lower case (<c>us</c>, <c>jp</c>).</summary>
    public string? OriginalCountry { get; set; }

    /// <summary>ISO 639-1 code.</summary>
    public string? OriginalLanguage { get; set; }

    /// <summary>ISO 3166-1 alpha-2 of the network's country (<c>us</c> for Netflix): whose clock <see cref="AirTime"/> reads.</summary>
    public string? NetworkCountry { get; set; }

    public SeriesType SeriesType { get; set; } = SeriesType.Standard;

    /// <summary>Numbering shown and used for naming. Changed only through the order switch (preview, apply, undo).</summary>
    public EpisodeOrder Ordering { get; set; } = EpisodeOrder.Tvdb;

    /// <summary>TMDB episode group id when <see cref="Ordering"/> is <see cref="EpisodeOrder.TmdbEpisodeGroup"/>.</summary>
    public string? EpisodeGroupId { get; set; }

    public string? EpisodeGroupName { get; set; }

    public EpisodeGroupType? EpisodeGroupType { get; set; }

    /// <summary>Episodes of the alternative order TVDB has no counterpart for (listed, not tracked).</summary>
    public List<OrderOnlyEpisode> OrderOnlyEpisodes { get; set; } = [];

    public List<string> Genres { get; set; } = [];

    /// <summary>Feeds the parser's matching (and the compat <c>alternateTitles</c>).</summary>
    public List<AlternativeTitle> AlternativeTitles { get; set; } = [];

    public List<MediaImage> Images { get; set; } = [];

    public DateOnly? FirstAired { get; set; }

    public DateOnly? LastAired { get; set; }

    /// <summary>Only the value inherited when a version is created. Never used to resolve an existing file's path.</summary>
    public int DefaultRootFolderId { get; set; }

    public RootFolder DefaultRootFolder { get; set; } = null!;

    [SetWhenAdded]
    public DateTime AddedAt { get; set; }

    public DateTime? LastMetadataRefreshAt { get; set; }

    /// <summary>
    /// Why the refresh's safety net last refused this show (what it would have removed and added); null once a refresh
    /// goes through. Stored so the health check keeps saying it across a restart.
    /// </summary>
    public string? RefreshRefusedDetail { get; set; }

    /// <summary>TheXEM has a scene ↔ TVDB mapping for this show: releases may number episodes differently from TVDB.</summary>
    public bool UseSceneNumbering { get; set; }

    /// <summary>
    /// Last time the XEM mapping was fetched (successfully, mapping or not); null when it never was. Before
    /// <see cref="SceneNumberingAskedBefore"/>: the show was just added and TheXEM has not answered yet.
    /// </summary>
    public DateTime? SceneNumberingRefreshedAt { get; set; }

    /// <summary>The times of <see cref="SceneNumberingRefreshedAt"/> before this one are not dates: TheXEM is being asked.</summary>
    public static readonly DateTime SceneNumberingAskedBefore = DateTime.UnixEpoch.AddDays(1);

    public ICollection<SeriesVersion> Versions { get; set; } = [];

    public ICollection<Season> Seasons { get; set; } = [];

    public ICollection<Episode> Episodes { get; set; } = [];

    public ICollection<Tag> Tags { get; set; } = [];

    /// <summary>Computed: at least one monitored version. Not mapped.</summary>
    public bool Monitored => Versions.Any(v => v.Monitored);

    public static Series FromMetadata(SeriesMetadata metadata, int defaultRootFolderId, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var series = new Series
        {
            Title = metadata.Title,
            SortTitle = Movies.SortTitle.Build(metadata.Title),
            DefaultRootFolderId = defaultRootFolderId,
            SeriesType = metadata.SuggestedType,
        };
        series.ApplyMetadata(metadata, now);
        return series;
    }

    /// <summary>Refreshes the series-level cache. Seasons and episodes are synchronised by the slice (they carry per-version state).</summary>
    public void ApplyMetadata(SeriesMetadata metadata, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        TvdbId = metadata.TvdbId ?? TvdbId;
        TmdbId = metadata.TmdbId ?? TmdbId;
        ImdbId = metadata.ImdbId ?? ImdbId;
        Title = metadata.Title;
        OriginalTitle = metadata.OriginalTitle;
        SortTitle = Movies.SortTitle.Build(metadata.Title);
        Year = metadata.Year;
        Overview = metadata.Overview;
        Status = metadata.Status;
        Network = metadata.Network;
        Runtime = metadata.Runtime;
        AirTime = metadata.AirTime;
        OriginalCountry = metadata.OriginalCountry;
        OriginalLanguage = metadata.OriginalLanguage;
        NetworkCountry = metadata.NetworkCountry;
        Genres = [.. metadata.Genres];
        AlternativeTitles = [.. metadata.AlternativeTitles];
        Images = [.. metadata.Images];
        FirstAired = metadata.FirstAired;
        LastAired = metadata.LastAired;
        LastMetadataRefreshAt = now;
    }
}
