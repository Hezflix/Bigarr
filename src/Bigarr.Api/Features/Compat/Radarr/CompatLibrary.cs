using System.Linq.Expressions;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Decision;
using Bigarr.Domain.Auth;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Compat.Radarr;

/// <summary>One line of the compat library: a version and its film. The line's <c>id</c> is the version's.</summary>
public sealed record CompatRow(Movie Movie, MovieVersion Version);

/// <summary>
/// The API key's view applied before mapping: <c>default</c> shows a film as its default version,
/// <c>all</c> one line per version, <c>version:&lt;name&gt;</c> only the versions of that name. An id outside the view
/// does not exist for the caller.
/// </summary>
public sealed class CompatLibrary(MovieService movies, BigarrDbContext db, CustomFormatScorer scorer, FileFormatMatches matches)
{
    public static bool Sees(CompatView view, MovieVersion version)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(version);

        return view.Kind switch
        {
            CompatViewKind.Default => version.IsDefault,
            CompatViewKind.All => true,
            _ => string.Equals(version.Name, view.VersionName, StringComparison.Ordinal),
        };
    }

    /// <summary>The version the view designates in a film, or null: the default one, the named one; <c>all</c> designates nothing.</summary>
    public static MovieVersion? Designated(CompatView view, Movie movie)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(movie);

        return view.Kind switch
        {
            CompatViewKind.Default => movie.Versions.FirstOrDefault(v => v.IsDefault),
            CompatViewKind.Version => movie.Versions.FirstOrDefault(v => v.Name == view.VersionName),
            _ => null,
        };
    }

    /// <summary>The versions the view shows, as a predicate the database evaluates.</summary>
    public static Expression<Func<MovieVersion, bool>> Predicate(CompatView view) => view.Kind switch
    {
        CompatViewKind.Default => v => v.IsDefault,
        CompatViewKind.All => v => true,
        _ => v => v.Name == view.VersionName,
    };

    /// <summary>Every line of the view, films sorted by title.</summary>
    public Task<List<CompatRow>> RowsAsync(CompatView view, CancellationToken ct) => RowsAsync(view, null, ct);

    /// <summary>
    /// The lines of the view whose film matches <paramref name="films"/>, evaluated by the database. Reads what a line
    /// shows, not <see cref="MovieService.WithGraph"/>: that one joins the profile's format scores to every version.
    /// </summary>
    public async Task<List<CompatRow>> RowsAsync(CompatView view, Expression<Func<Movie, bool>>? films, CancellationToken ct)
    {
        var predicate = Predicate(view);
        var query = db.Movies.AsNoTracking()
            .Include(m => m.Versions).ThenInclude(v => v.RootFolder)
            .Include(m => m.Versions).ThenInclude(v => v.File!).ThenInclude(f => f.Quality)
            .Include(m => m.Versions).ThenInclude(v => v.Tags)
            .AsSplitQuery()
            .Where(m => m.Versions.AsQueryable().Any(predicate));
        if (films is not null)
        {
            query = query.Where(films);
        }

        var found = await query.OrderBy(m => m.SortTitle).ThenBy(m => m.Year).ToListAsync(ct);
        if (found.Count == 0)
        {
            return [];
        }

        var profiles = await db.QualityProfiles.AsNoTracking().Include(p => p.FormatScores).ToDictionaryAsync(p => p.Id, ct);
        foreach (var version in found.SelectMany(m => m.Versions))
        {
            version.QualityProfile = profiles[version.QualityProfileId];
        }

        return found.SelectMany(m => m.Versions.Where(v => Sees(view, v)).OrderByDescending(v => v.IsDefault).ThenBy(v => v.Id).Select(v => new CompatRow(m, v))).ToList();
    }

    /// <summary>
    /// <see cref="RadarrMapper.AssessAsync"/> for a whole list, by version id, with each file's custom formats remembered
    /// between requests. Never prunes <see cref="FileFormatMatches"/>: a view sees only some of the library's files.
    /// </summary>
    public async Task<Dictionary<int, FileAssessment>> AssessAsync(IReadOnlyCollection<CompatRow> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var result = new Dictionary<int, FileAssessment>();
        if (rows.All(r => r.Version.File is null))
        {
            return result;
        }

        var calculator = await scorer.CalculatorAsync(ct);
        var signature = await scorer.SignatureAsync(ct);
        var names = await scorer.NamesAsync(ct);
        foreach (var (movie, version) in rows)
        {
            if (version.File is not { } file)
            {
                continue;
            }

            var input = new FileFormatInput(
                file.OriginalReleaseTitle, file.RelativePath, file.Size, file.IndexerFlags, file.QualityId, file.Languages, file.Edition, file.ReleaseGroup, movie.Year, movie.OriginalLanguage);
            var ids = matches.Match(file.Id, input, file.Quality, calculator, signature);
            var score = ProfileRanking.FormatScore(version.QualityProfile, ids);
            var cutoffMet = ProfileRanking.CutoffMet(version.QualityProfile, file.QualityId) && score >= version.QualityProfile.CutoffFormatScore;
            result[version.Id] = new FileAssessment(ids.Select(id => names[id]).ToList(), ids, score, cutoffMet);
        }

        return result;
    }

    /// <summary>The line behind a compat id, or null when the version is unknown or outside the view.</summary>
    public async Task<CompatRow?> FindAsync(CompatView view, int versionId, CancellationToken ct)
    {
        // The film's id first: filtering films on their versions scans the whole table, once per query of the graph.
        var movieId = await db.MovieVersions.Where(v => v.Id == versionId).Select(v => (int?)v.MovieId).FirstOrDefaultAsync(ct);
        var movie = movieId is { } id ? await FindMovieAsync(id, ct) : null;
        var version = movie?.Versions.FirstOrDefault(v => v.Id == versionId);
        return movie is null || version is null || !Sees(view, version) ? null : new CompatRow(movie, version);
    }

    public Task<Movie?> FindMovieByTmdbAsync(int tmdbId, CancellationToken ct) =>
        movies.WithGraph().FirstOrDefaultAsync(m => m.TmdbId == tmdbId, ct);

    public Task<Movie?> FindMovieAsync(int movieId, CancellationToken ct) =>
        movies.WithGraph().FirstOrDefaultAsync(m => m.Id == movieId, ct);

    /// <summary>The version ids the view shows, for filtering the queue and the history without loading films.</summary>
    public async Task<HashSet<int>> VisibleVersionIdsAsync(CompatView view, CancellationToken ct)
    {
        var predicate = Predicate(view);
        var ids = await movies.WithGraph().SelectMany(m => m.Versions.AsQueryable().Where(predicate).Select(v => v.Id)).ToListAsync(ct);
        return ids.ToHashSet();
    }
}
