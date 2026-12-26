using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Downloads;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Media;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Decision;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Downloads;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Parsing.Model;
using Bigarr.Parsing.Qualities;
using Microsoft.EntityFrameworkCore;
using ParserQuality = Bigarr.Parsing.Qualities.Quality;

namespace Bigarr.Api.Features.Import;

/// <summary>
/// Manual import: list the video files of a path or of a queued download with what Bigarr makes of
/// them (film, quality, version that would take it, reasons), then import what the user picked, forced.
/// </summary>
public sealed class ManualImportService(BigarrDbContext db, ImportService importer, MediaManagementService settings, DownloadClientResolver resolver, TargetContextFactory contexts, CustomFormatScorer scorer, QueueState queue, ManualImportProgress progress, FfmpegConcatenator concatenator, ILogger<ManualImportService> logger)
{
    public async Task<Result<ManualImportResponse>> ListAsync(string? path, int? grabId, int? movieId, CancellationToken ct)
    {
        Grab? grab = null;
        string? releaseTitle = null;
        MovieVersion? grabbedFor = null;
        if (grabId is not null)
        {
            grab = await db.Grabs.AsNoTracking().Include(g => g.Targets).FirstOrDefaultAsync(g => g.Id == grabId, ct);
            if (grab is null)
            {
                return Failure.NotFound("Queue item");
            }

            releaseTitle = grab.ReleaseTitle;
            var targetId = grab.Targets.Select(t => (int?)t.TargetId).FirstOrDefault();
            grabbedFor = targetId is null ? null : await db.MovieVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == targetId, ct);

            if (string.IsNullOrWhiteSpace(path))
            {
                var located = await LocateAsync(grab, ct);
                if (!located.IsSuccess)
                {
                    return located.Failure!;
                }

                path = located.Value;
            }
        }

        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            return Failure.Invalid("A path is required", "Give an absolute path, or the id of a queued download.");
        }

        path = Path.GetFullPath(path.Trim());
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return Failure.Invalid("Path not found", $"'{path}' does not exist or is not accessible from Bigarr.");
        }

        var config = await settings.GetAsync(ct);
        var known = await FilmAsync(grabbedFor?.MovieId, ct) ?? await FilmAsync(movieId, ct);
        // A folder holds a few films: match on the bare films, then load versions, profiles and files of the matched ones.
        var library = known is null ? LibraryIndex.Build(await db.Movies.AsNoTracking().OrderBy(m => m.Id).ToListAsync(ct)) : null;
        var definitions = await db.QualityDefinitions.AsNoTracking().ToDictionaryAsync(q => q.Id, ct);
        var calculator = await scorer.CalculatorAsync(ct);
        var extraFolders = config.ImportExtraFiles ? new ExtraFolders(ExtraFiles.ParseExtensions(config.ExtraFileExtensions)) : null;
        var listingRoot = File.Exists(path) ? Path.GetDirectoryName(path)! : path;

        var files = File.Exists(path)
            ? [new FileInfo(path)]
            : new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => VideoFiles.IsVideo(f.Name) && !f.Name.EndsWith(".bigarr-partial", StringComparison.Ordinal) && !MergedParts.IsScratch(f))
                .OrderByDescending(f => f.Length)
                .ToList();

        var matches = files.Select(file =>
        {
            var parsedRelease = releaseTitle is null ? null : ReleaseMatcher.TryParse(releaseTitle);
            var parsedFile = ImportService.TryParsePath(file.FullName);
            // The grab's release group override shows as the group, like its quality and languages; a file nothing parsed stays unparsed.
            var parsed = parsedRelease ?? parsedFile;
            parsed = parsed is null ? null : ImportService.Regrouped(grab, parsed);
            var quality = ImportService.Overridden(grab, ImportService.QualityOf(parsedRelease, parsedFile));
            var release = new ReleaseInfo { Guid = file.FullName, Title = releaseTitle ?? file.Name, IndexerName = "manual import", Size = file.Length };

            var movie = known;
            string? matchReason = null;
            if (library is not null)
            {
                (movie, matchReason) = ReleaseMatcher.FindMovie(parsed, release, library);
                if (movie is null && parsedFile is not null && !ReferenceEquals(parsed, parsedFile))
                {
                    (movie, matchReason) = ReleaseMatcher.FindMovie(parsedFile, release, library);
                }
            }

            return (File: file, Release: release, Parsed: parsed, Quality: quality, Movie: movie, Reason: matchReason);
        }).ToList();

        var matchedIds = matches.Where(m => m.Movie is not null).Select(m => m.Movie!.Id).Distinct().ToList();
        var movies = known is not null ? [known] : await contexts.MoviesWithVersions().Where(m => matchedIds.Contains(m.Id)).ToListAsync(ct);
        var moviesById = movies.ToDictionary(m => m.Id);
        var targetsByMovie = await contexts.BuildAsync(movies, ct);

        var rows = new List<ManualImportFileResponse>();
        foreach (var (file, release, parsed, quality, matched, reason) in matches)
        {
            var qualityName = definitions.GetValueOrDefault(quality.Quality.Id)?.Name ?? quality.Quality.Name;
            var movie = matched is null ? null : moviesById.GetValueOrDefault(matched.Id);
            var matchReason = matched is not null && movie is null ? $"{matched.Title} was removed from the library during the listing" : reason;

            var options = new List<ImportVersionOption>();
            int? suggested = grabbedFor?.Id;
            if (movie is not null)
            {
                var judged = parsed ?? new ParsedMovieInfo();
                judged.Quality ??= quality;
                var formats = calculator.Match(CustomFormatScorer.ReleaseInput(judged, release, movie.Year, movie.OriginalLanguage));
                var candidate = new ReleaseCandidate(release, judged, 0) { CustomFormatIds = formats.Select(f => f.Id).ToList() };
                var decisions = targetsByMovie[movie.Id].Select(t => ImportService.Evaluator.Evaluate(candidate, t)).ToList();
                options = decisions.Select(d =>
                {
                    var version = (MovieVersion)d.Target.Target;
                    return new ImportVersionOption(version.Id, version.Name, version.IsDefault, d.Approved, d.Rejections.Select(r => r.Reason).ToList());
                }).ToList();
                suggested ??= VersionAttribution.Choose(decisions)?.Target.Target.Id ?? movie.Versions.FirstOrDefault(v => v.IsDefault)?.Id;
            }

            rows.Add(new ManualImportFileResponse(
                file.FullName,
                File.Exists(path) ? file.Name : Path.GetRelativePath(path, file.FullName),
                file.Name,
                file.Length,
                VideoFiles.LooksLikeSample(file.Name),
                parsed?.PrimaryMovieTitle,
                parsed is { Year: > 0 } ? parsed.Year : null,
                quality.Quality.Id,
                qualityName,
                quality.Revision?.Version ?? 1,
                quality.Revision?.IsRepack ?? false,
                string.IsNullOrWhiteSpace(parsed?.Edition) ? null : parsed!.Edition,
                string.IsNullOrWhiteSpace(parsed?.ReleaseGroup) ? null : parsed!.ReleaseGroup,
                parsed?.Languages?.Where(l => l.Id > 0).Select(l => l.Name).Where(n => n is not null).Cast<string>().ToList() ?? [],
                movie?.Id,
                movie?.Title,
                movie?.Year,
                movie is null ? matchReason : null,
                suggested,
                options,
                ListExtras(file.FullName, grab is null ? null : path, extraFolders, listingRoot)));
        }

        return Result<ManualImportResponse>.Ok(new ManualImportResponse(path, grab?.Id, releaseTitle, config.TransferMode, rows));
    }

    /// <summary>One film with its versions, profiles and files; null without an id or when it is not in the library.</summary>
    private async Task<Movie?> FilmAsync(int? id, CancellationToken ct) =>
        id is null ? null : await contexts.MoviesWithVersions().FirstOrDefaultAsync(m => m.Id == id, ct);

    public async Task<Result<List<ManualImportResultResponse>>> ImportAsync(ManualImportRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Files is null || request.Files.Count == 0)
        {
            return Failure.Invalid("Nothing to import", "Pick at least one file.");
        }

        if (await RefuseActiveGrabAsync(db, request.Files.Select(f => f.GrabId), ct) is { } refused)
        {
            return refused;
        }

        var config = await settings.GetAsync(ct);
        var mode = request.TransferMode ?? config.TransferMode;
        var results = new List<ManualImportResultResponse>();
        using var counter = progress.Start(request.ProgressId, request.Files.Count);
        foreach (var item in request.Files)
        {
            results.Add(await ImportOneAsync(item, mode, config, ct));
            db.ChangeTracker.Clear();
            counter.Advance();
        }

        queue.RequestRefresh();
        return Result<List<ManualImportResultResponse>>.Ok(results);
    }

    /// <summary>
    /// A manual import takes a download nobody is working on: one whose import failed, or one that is over. An active
    /// one belongs to the poller or to the import worker: 409.
    /// </summary>
    internal static async Task<Failure?> RefuseActiveGrabAsync(BigarrDbContext db, IEnumerable<int?> grabIds, CancellationToken ct)
    {
        var ids = grabIds.Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return null;
        }

        var grabs = await db.Grabs.AsNoTracking().Where(g => ids.Contains(g.Id)).Select(g => new { g.ReleaseTitle, g.State }).ToListAsync(ct);
        var active = grabs.FirstOrDefault(g => g.State.IsActive());
        return active is null
            ? null
            : Failure.Conflict("This download cannot be imported by hand yet", $"{active.ReleaseTitle} is in state {active.State}; only a failed import, or a download that is over, can be imported by hand.");
    }

    private async Task<ManualImportResultResponse> ImportOneAsync(ManualImportItemRequest item, TransferMode mode, MediaManagementConfig config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(item.Path) || !Path.IsPathRooted(item.Path) || !File.Exists(item.Path))
        {
            return new ManualImportResultResponse(item.Path, item.VersionId, false, "File not found.", null, null, false);
        }

        (List<string>? Paths, string? Error)? parts = item.PartPaths is { Count: > 0 } ? MergedParts.Validate(item.Path, item.PartPaths) : null;
        if (parts is { Error: { } partError })
        {
            return new ManualImportResultResponse(item.Path, item.VersionId, false, partError, null, null, false);
        }

        var version = await importer.LoadVersionAsync(item.VersionId, ct);
        if (version is null)
        {
            return new ManualImportResultResponse(item.Path, item.VersionId, false, "Version not found.", null, null, false);
        }

        Grab? grab = null;
        if (item.GrabId is not null)
        {
            grab = await db.Grabs.Include(g => g.Targets).FirstOrDefaultAsync(g => g.Id == item.GrabId, ct);
            if (grab is null)
            {
                return new ManualImportResultResponse(item.Path, item.VersionId, false, "Queue item not found.", null, null, false);
            }

            if (grab.Targets.Count == 0)
            {
                grab.AddTarget(version);
            }
        }

        var parsedRelease = grab is null ? null : ReleaseMatcher.TryParse(grab.ReleaseTitle);
        var parsedFile = ImportService.TryParsePath(item.Path);
        var quality = ImportService.Overridden(grab, ImportService.QualityOf(parsedRelease, parsedFile));
        if (item.QualityId is { } qualityId)
        {
            var picked = ParserQuality.All.FirstOrDefault(q => q.Id == qualityId);
            if (picked is null)
            {
                return new ManualImportResultResponse(item.Path, item.VersionId, false, $"Unknown quality {qualityId}.", null, null, false);
            }

            quality = new QualityModel(picked, quality.Revision);
        }

        var parsed = ImportService.Regrouped(grab, parsedRelease ?? parsedFile);
        if (item.ReleaseGroup is not null)
        {
            // The group the user typed wins over the names'; blank means the file has none.
            parsed ??= new ParsedMovieInfo();
            parsed.ReleaseGroup = item.ReleaseGroup.Trim();
        }

        var releaseTitle = grab?.ReleaseTitle ?? Path.GetFileNameWithoutExtension(item.Path);
        // A film split in parts (CD1, CD2): stitched into one file first (MergedParts), imported as that one file.
        string? merged = null;
        if (parts is { Paths: { } partPaths })
        {
            var stitched = await MergedParts.StitchAsync(concatenator, Path.GetFullPath(Path.Combine(version.RootFolder.Path, version.FolderName)), partPaths, logger, ct);
            if (stitched.Path is null)
            {
                return new ManualImportResultResponse(item.Path, item.VersionId, false, stitched.Error, null, null, false);
            }

            merged = stitched.Path;
        }

        var plan = new ImportPlan(
            merged ?? item.Path,
            version,
            releaseTitle,
            parsed,
            quality,
            grab?.IndexerFlags ?? IndexerFlags.None,
            grab,
            Force: true,
            mode,
            // A merged file sits alone in its folder: its extras are looked for next to the first part.
            ExtraPaths: item.ExtraPaths ?? (merged is null ? null : ExtraPathsNextTo(item.Path, config)),
            MergedFrom: parts?.Paths);
        try
        {
            var outcome = await importer.ExecuteAsync(plan, ct);
            if (outcome.Success)
            {
                logger.LogInformation("Manually imported {Path}{Parts} → {Destination} for {Movie} [{Version}]", item.Path, parts?.Paths is { } p ? $" (+{p.Count - 1} parts merged)" : string.Empty, outcome.DestinationPath, version.Movie.Title, version.Name);
            }

            return new ManualImportResultResponse(item.Path, item.VersionId, outcome.Success, outcome.Reason, outcome.File?.Id, outcome.DestinationPath, outcome.Upgraded);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Manual import of {Path} crashed", item.Path);
            return new ManualImportResultResponse(item.Path, item.VersionId, false, ex.Message, null, null, false);
        }
        finally
        {
            if (merged is not null)
            {
                MergedParts.DeleteScratch(merged, logger);
            }
        }
    }

    /// <summary>The extra files the settings would take next to <paramref name="video"/> (the first part of a merge).</summary>
    private List<string> ExtraPathsNextTo(string video, MediaManagementConfig config) =>
        !config.ImportExtraFiles
            ? []
            : ListExtras(video, null, new ExtraFolders(ExtraFiles.ParseExtensions(config.ExtraFileExtensions)), Path.GetDirectoryName(video)!).Select(e => e.Path).ToList();

    /// <summary>What the import would bring with this video; the user keeps or drops each one. Nothing when the setting is off.</summary>
    private List<ManualImportExtraResponse> ListExtras(string video, string? releasePath, ExtraFolders? folders, string listingRoot)
    {
        if (folders is null)
        {
            return [];
        }

        try
        {
            return ExtraFiles.Find(video, releasePath, folders)
                .Select(c => new ManualImportExtraResponse(
                    c.Source.FullName, Path.GetRelativePath(listingRoot, c.Source.FullName), c.Name.Extension, c.Name.Kind, c.Name.Language, c.Name.Forced, c.Name.HearingImpaired))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The extra files next to {Video} could not be listed: {Message}", video, ex.Message);
            return [];
        }
    }

    /// <summary>Where the client put the download, asked to the client itself.</summary>
    private async Task<Result<string>> LocateAsync(Grab grab, CancellationToken ct)
    {
        if (grab.DownloadClientId is null || grab.DownloadId is null)
        {
            return Failure.Invalid("No download client", "This grab is not attached to a download client.");
        }

        var client = await db.DownloadClients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == grab.DownloadClientId, ct);
        if (client is null)
        {
            return Failure.Invalid("Download client deleted", $"{grab.DownloadClientName} no longer exists; give the path by hand.");
        }

        try
        {
            var items = await resolver.For(client).GetItemsAsync(client, ct);
            var item = items.FirstOrDefault(i => string.Equals(i.DownloadId, grab.DownloadId, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                return Failure.Invalid("Torrent gone", $"{client.Name} no longer lists this torrent; give the path by hand.");
            }

            return string.IsNullOrWhiteSpace(item.OutputPath)
                ? Failure.Invalid("No path", $"{client.Name} did not report where the files are; give the path by hand.")
                : Result<string>.Ok(item.OutputPath);
        }
        catch (DownloadClientException ex)
        {
            return new Failure(StatusCodes.Status502BadGateway, "Download client unreachable", ex.Message);
        }
    }
}
