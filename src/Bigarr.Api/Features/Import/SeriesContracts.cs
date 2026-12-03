using Bigarr.Domain.Library;
using Bigarr.Domain.Naming;

namespace Bigarr.Api.Features.Import;

public sealed record SeriesNamingTokenResponse(string Token, string Description, string Example, SeriesTokenScope Scope);

/// <summary>Sonarr's episode naming, as Settings → Media management shows it.</summary>
public sealed record SeriesNamingResponse(
    bool RenameEpisodes,
    string SeriesFolderTemplate,
    string SeasonFolderTemplate,
    string SpecialsFolderName,
    string StandardEpisodeTemplate,
    string DailyEpisodeTemplate,
    string AnimeEpisodeTemplate,
    MultiEpisodeStyle MultiEpisodeStyle,
    SeriesNamingPreviewResponse Preview,
    List<SeriesNamingTokenResponse> Tokens,
    /// <summary>Sonarr's "Replace Illegal Characters": on replaces them, off removes them.</summary>
    bool ReplaceIllegalCharacters = true,
    /// <summary>Sonarr's "Colon Replacement": delete, dash, spaceDash, spaceDashSpace, smart or custom.</summary>
    ColonReplacement ColonReplacement = ColonReplacement.Smart,
    /// <summary>What a colon becomes in <c>custom</c> mode.</summary>
    string CustomColonReplacement = "");

public sealed record SeriesNamingRequest(
    bool RenameEpisodes,
    string SeriesFolderTemplate,
    string SeasonFolderTemplate,
    string SpecialsFolderName,
    string StandardEpisodeTemplate,
    string DailyEpisodeTemplate,
    string AnimeEpisodeTemplate,
    MultiEpisodeStyle MultiEpisodeStyle,
    /// <summary>Null leaves the setting as it is.</summary>
    bool? ReplaceIllegalCharacters = null,
    /// <summary>Null leaves the setting as it is.</summary>
    ColonReplacement? ColonReplacement = null,
    /// <summary>Null leaves the setting as it is. Without a character Sonarr refuses (<c>: \ / &lt; &gt; ? * | "</c>).</summary>
    string? CustomColonReplacement = null);

/// <summary>Draft templates and naming settings; a null template is not previewed, null settings are Sonarr's defaults. Used while typing.</summary>
public sealed record SeriesNamingPreviewRequest(
    string? SeriesFolderTemplate = null,
    string? SeasonFolderTemplate = null,
    string? SpecialsFolderName = null,
    string? StandardEpisodeTemplate = null,
    string? DailyEpisodeTemplate = null,
    string? AnimeEpisodeTemplate = null,
    MultiEpisodeStyle MultiEpisodeStyle = MultiEpisodeStyle.PrefixedRange,
    bool? ReplaceIllegalCharacters = null,
    ColonReplacement? ColonReplacement = null,
    string? CustomColonReplacement = null,
    /// <summary>A title to render instead of the sample series', to see what the settings do to it.</summary>
    string? SampleTitle = null);

/// <summary>Each template rendered on Sonarr's sample series, with the errors that would refuse it.</summary>
public sealed record SeriesNamingPreviewResponse(
    string? SeriesFolder,
    string? SeasonFolder,
    string? SpecialsFolder,
    string? StandardEpisode,
    string? MultiEpisode,
    string? DailyEpisode,
    string? AnimeEpisode,
    Dictionary<string, List<string>> Errors);

// ---- manual import ----------------------------------------------------------------------------------------------------

public sealed record SeriesManualImportEpisode(int Id, int SeasonNumber, int EpisodeNumber, int? AbsoluteEpisodeNumber, string Title, bool HasFile);

public sealed record SeriesManualImportVersion(int Id, string Name, bool IsDefault);

/// <param name="Rejections">Why the import would not take it on its own (not an upgrade, not mapped); the user can force it.</param>
public sealed record SeriesManualImportFileResponse(
    string Path,
    string RelativePath,
    string Name,
    long Size,
    bool IsSample,
    int QualityId,
    string Quality,
    int RevisionVersion,
    string? ReleaseGroup,
    List<string> Languages,
    int? SeriesId,
    string? SeriesTitle,
    int? VersionId,
    List<SeriesManualImportVersion> Versions,
    int? SeasonNumber,
    List<SeriesManualImportEpisode> Episodes,
    /// <summary>Why no series or episode was found; null when the mapper proposes episodes.</summary>
    string? MatchReason,
    List<string> Rejections,
    List<ManualImportExtraResponse> Extras);

public sealed record SeriesManualImportResponse(
    string Path,
    int? GrabId,
    string? ReleaseTitle,
    TransferMode DefaultTransferMode,
    List<SeriesManualImportFileResponse> Files);

/// <param name="ReleaseGroup">The file's release group: null keeps the one the names give, blank imports it without one.</param>
/// <param name="PartPaths">
/// Files stitched after <paramref name="Path"/>, in this order, into the one file the episodes get (a pack that splits an
/// episode in two). Copied by ffmpeg without re-encoding; the parts themselves stay where they are.
/// </param>
public sealed record SeriesManualImportItemRequest(string Path, int VersionId, List<int> EpisodeIds, int? QualityId = null, int? GrabId = null, List<string>? ExtraPaths = null, string? ReleaseGroup = null, List<string>? PartPaths = null);

/// <param name="ProgressId">Chosen by the caller: <c>GET /api/v1/manualimport/progress/{id}</c> counts the files done while the import runs.</param>
public sealed record SeriesManualImportRequest(List<SeriesManualImportItemRequest> Files, TransferMode? TransferMode = null, Guid? ProgressId = null);

public sealed record SeriesManualImportResultResponse(string Path, int VersionId, bool Imported, string? Reason, int? EpisodeFileId, string? DestinationPath, bool Upgraded, List<string> Episodes);

/// <summary>Attach a file the scan could not place to episodes, where it lies. <paramref name="Replace"/> sends a file already holding one of them to the recycle bin.</summary>
public sealed record AssignUnmatchedRequest(List<int> EpisodeIds, bool Rename = false, bool Replace = false, int? QualityId = null);

// ---- rename -------------------------------------------------------------------------------------------------------------

public sealed record SeriesRenamePreviewResponse(
    int VersionId,
    string VersionName,
    int EpisodeFileId,
    int SeasonNumber,
    List<string> Episodes,
    string CurrentRelativePath,
    string NewRelativePath,
    bool Changed,
    List<ExtraRenamePreviewResponse> Extras);

public sealed record SeriesRenameRequest(int SeriesId, int? VersionId = null, int? SeasonNumber = null, List<int>? EpisodeFileIds = null);

public sealed record SeriesRenameResultResponse(int EpisodeFileId, string RelativePath, bool Renamed, string? Error);

// ---- episode files ------------------------------------------------------------------------------------------------------

public sealed record EpisodeExtraResponse(int Id, string RelativePath, string Extension, Bigarr.Domain.Movies.ExtraFileKind Kind, string? Language, bool Forced, bool HearingImpaired);

/// <summary>An episode file with what the "info" action shows.</summary>
public sealed record EpisodeFileDetailResponse(
    int Id,
    int VersionId,
    string VersionName,
    string RelativePath,
    string Path,
    long Size,
    DateTime DateAdded,
    string Quality,
    int RevisionVersion,
    string? ReleaseGroup,
    List<string> Languages,
    string? OriginalReleaseTitle,
    Bigarr.Domain.Movies.MediaInfo? MediaInfo,
    List<string> CustomFormats,
    int CustomFormatScore,
    List<SeriesManualImportEpisode> Episodes,
    List<EpisodeExtraResponse> Extras);
