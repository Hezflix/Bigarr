using System.Globalization;
using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.History;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Series;

/// <summary>
/// Sonarr's "edit file" for an episode file: the release group, the quality and the languages it really has (an episode
/// file has no edition). Custom formats and the cutoff are judged at read time, so they follow at once; nothing moves on
/// disk. A hardlink of a film's file is the film's to describe: it is edited from the film. Journaled per episode as
/// <see cref="HistoryEventType.FileEdited"/>, like a rename. The season's edit applies the same change to every file of
/// one season of one version, in one save.
/// </summary>
public sealed class EpisodeFileEditService(BigarrDbContext db, TimeProvider time)
{
    public async Task<Result<EpisodeFile>> UpdateAsync(int seriesId, int fileId, UpdateEpisodeFileRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = await ValidateAsync(request, ct);
        if (invalid is not null)
        {
            return invalid;
        }

        var file = await Files()
            .FirstOrDefaultAsync(f => f.Id == fileId && f.Version.SeriesId == seriesId, ct);
        if (file is null)
        {
            return Failure.NotFound("Episode file");
        }

        if (file.IsFilmLink)
        {
            return Failure.Conflict("A film's file", "This file is a hardlink of a film's file: edit the film's file and it follows.");
        }

        var quality = await QualityAsync(request, ct);
        if (Apply(file, request, quality, time.GetUtcNow().UtcDateTime))
        {
            // Only rows change, nothing on disk: the request's token may still cancel the save.
            await db.SaveChangesAsync(ct);
        }

        return Result<EpisodeFile>.Ok(file);
    }

    /// <summary>
    /// The same edit on every file of one season of one version: a field left out keeps each file's own value. A
    /// hardlink of a film's file is skipped (the film describes it). One save: every file changes, or none.
    /// </summary>
    public async Task<Result<SeasonFilesEdit>> UpdateSeasonAsync(int seriesId, int versionId, int seasonNumber, UpdateEpisodeFileRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = await ValidateAsync(request, ct);
        if (invalid is not null)
        {
            return invalid;
        }

        if (!await db.SeriesVersions.AnyAsync(v => v.Id == versionId && v.SeriesId == seriesId, ct))
        {
            return Failure.NotFound("Series version");
        }

        var files = await Files()
            .Where(f => f.VersionId == versionId && f.SeasonNumber == seasonNumber)
            .OrderBy(f => f.RelativePath)
            .ToListAsync(ct);
        var quality = await QualityAsync(request, ct);
        var now = time.GetUtcNow().UtcDateTime;
        var edited = files.Where(f => !f.IsFilmLink).Count(f => Apply(f, request, quality, now));
        if (edited > 0)
        {
            // Only rows change, nothing on disk: the request's token may still cancel the save.
            await db.SaveChangesAsync(ct);
        }

        return Result<SeasonFilesEdit>.Ok(new SeasonFilesEdit(edited, files.Count(f => f.IsFilmLink)));
    }

    private IQueryable<EpisodeFile> Files() => db.EpisodeFiles
        .Include(f => f.Quality)
        .Include(f => f.Version).ThenInclude(v => v.Series)
        .Include(f => f.Episodes).ThenInclude(t => t.Episode)
        .AsSplitQuery();

    private async Task<Failure?> ValidateAsync(UpdateEpisodeFileRequest request, CancellationToken ct) =>
        FileFactsEdit.Validate(request.ReleaseGroup, null, request.Languages)
        ?? await FileFactsEdit.ValidateQualityAsync(request.QualityId, db, ct);

    private async Task<QualityDefinition?> QualityAsync(UpdateEpisodeFileRequest request, CancellationToken ct) =>
        request.QualityId is { } id ? await db.QualityDefinitions.FirstAsync(q => q.Id == id, ct) : null;

    /// <summary>Applies the request to one file and journals what changed, one line per episode. True when anything did.</summary>
    private bool Apply(EpisodeFile file, UpdateEpisodeFileRequest request, QualityDefinition? quality, DateTime now)
    {
        var changes = new Dictionary<string, string>();
        if (request.ReleaseGroup is not null)
        {
            var group = FileFactsEdit.Text(request.ReleaseGroup);
            if (FileFactsEdit.Record(changes, "releaseGroup", file.ReleaseGroup, group))
            {
                file.ReleaseGroup = group;
            }
        }

        if (quality is not null && quality.Id != file.QualityId)
        {
            FileFactsEdit.Record(changes, "quality", file.Quality.Name, quality.Name);
            file.QualityId = quality.Id;
            file.Quality = quality;
        }

        if (request.Languages is not null)
        {
            var languages = FileFactsEdit.Languages(request.Languages);
            if (FileFactsEdit.Record(changes, "languages", FileFactsEdit.Line(file.Languages), FileFactsEdit.Line(languages)))
            {
                file.Languages = languages;
            }
        }

        if (changes.Count == 0)
        {
            return false;
        }

        foreach (var target in file.Episodes)
        {
            var line = GrabService.SeriesHistory(file.Version, target, HistoryEventType.FileEdited, file.OriginalReleaseTitle, null, null, now);
            line.Data["episodeFileId"] = file.Id.ToString(CultureInfo.InvariantCulture);
            foreach (var (key, value) in changes)
            {
                line.Data[key] = value;
            }

            db.History.Add(line);
        }

        return true;
    }
}

/// <summary>What a season's edit did: the files that changed, and the film hardlinks it left to their film.</summary>
public sealed record SeasonFilesEdit(int Edited, int SkippedFilmLinks);
