using Bigarr.Domain.Movies;

namespace Bigarr.Domain.Tv;

/// <summary>A season of the series in the order in use (TVDB). Shared by every version; season 0 holds the specials.</summary>
public sealed class Season
{
    public int Id { get; set; }

    public int SeriesId { get; set; }

    public Series Series { get; set; } = null!;

    public int SeasonNumber { get; set; }

    public string? Title { get; set; }

    public string? Overview { get; set; }

    public List<MediaImage> Images { get; set; } = [];

    public bool IsSpecials => SeasonNumber == 0;
}

/// <summary>
/// Per-version season flag, like Sonarr's <c>seasons[].monitored</c>: toggling it cascades to the season's episodes
/// for that version, and it decides whether episodes that appear later in the season are monitored.
/// </summary>
public sealed class SeriesVersionSeason
{
    public int VersionId { get; set; }

    public SeriesVersion Version { get; set; } = null!;

    public int SeasonId { get; set; }

    public Season Season { get; set; } = null!;

    public bool Monitored { get; set; }

    /// <summary>"Keep as is": the automatic season alignment leaves this season of the version alone.</summary>
    public bool KeepReleaseGroups { get; set; }

    /// <summary>
    /// A release group the user chose for this season of the version, in place of the one with the most files: the
    /// tie-break, the alignment and its give-up use it while it is set. Null follows the files.
    /// </summary>
    public string? PinnedReleaseGroup { get; set; }
}

/// <summary>
/// "Align season" settings of a season of the series' other order (<see cref="Series.Ordering"/> other than TVDB), for
/// one version: the order's seasons have no <see cref="Season"/> row, so <see cref="SeriesVersionSeason"/> cannot hold
/// them. Kept for the order in use only: switching the order (or undoing a switch) drops them.
/// </summary>
public sealed class SeriesVersionOrderSeason
{
    public int VersionId { get; set; }

    public SeriesVersion Version { get; set; } = null!;

    /// <summary>The season's number in the order (<see cref="Episode.OrderSeasonNumber"/>).</summary>
    public int SeasonNumber { get; set; }

    /// <inheritdoc cref="SeriesVersionSeason.KeepReleaseGroups"/>
    public bool KeepReleaseGroups { get; set; }

    /// <inheritdoc cref="SeriesVersionSeason.PinnedReleaseGroup"/>
    public string? PinnedReleaseGroup { get; set; }
}
