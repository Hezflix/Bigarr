using System.Data.Common;
using Bigarr.Api.Features.Series;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Library;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bigarr.Api.Tests.Persistence;

/// <summary>
/// Targets are two tables (table per type). Joined to their episodes or files in one statement, SQLite builds the targets of the
/// whole library first; read by a split statement they come through an index. The first statement stays open meanwhile, so
/// both read one snapshot: a write in between must not shift the pairing.
/// </summary>
public sealed class TargetReadTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Reading_a_show_or_editing_a_season_never_walks_a_whole_table()
    {
        var (seriesId, versionId) = await SeedAsync();
        var plans = new QueryPlans();
        await using var db = _database.CreateContext(plans);

        Assert.Equal(3, (await new SeriesQueries(db, TimeProvider.System).EpisodesAsync(seriesId, null, default))!.Count);
        Assert.Equal(3, (await new SeriesQueries(db, TimeProvider.System).EpisodesAsync(seriesId, 1, default))!.Count);
        Assert.Empty((await new SeriesQueries(db, TimeProvider.System).EpisodesAsync(seriesId, 2, default))!);
        Assert.True((await new EpisodeFileEditService(db, TimeProvider.System).UpdateSeasonAsync(seriesId, versionId, 1, new UpdateEpisodeFileRequest(ReleaseGroup: "NEW"), default)).IsSuccess);

        Assert.Contains(plans.Steps, s => s.Contains("IX_EpisodeTargets_", StringComparison.Ordinal));
        Assert.DoesNotContain(plans.Steps, s => s.StartsWith("MATERIALIZE", StringComparison.Ordinal) || s.StartsWith("SCAN", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_episode_added_between_the_two_reads_leaves_the_others_their_versions()
    {
        var (seriesId, versionId) = await SeedAsync();
        await using var db = _database.CreateContext(new BeforeTargets(() => AddEpisode(seriesId, versionId, number: 2, file: null)));

        var episodes = (await new SeriesQueries(db, TimeProvider.System).EpisodesAsync(seriesId, null, default))!;

        Assert.Equal([1, 3, 5], episodes.Select(e => e.EpisodeNumber));
        Assert.All(episodes, e => Assert.Equal(versionId, Assert.Single(e.Versions).VersionId));
        await using var fresh = _database.CreateContext();
        Assert.Equal(4, await fresh.EpisodeTargets.CountAsync());
    }

    [Fact]
    public async Task A_file_imported_during_a_season_edit_leaves_the_others_their_history_lines()
    {
        var (seriesId, versionId) = await SeedAsync();
        await using var db = _database.CreateContext(new BeforeTargets(() => AddEpisode(seriesId, versionId, number: 2, file: "S01E02.mkv")));

        var edit = await new EpisodeFileEditService(db, TimeProvider.System).UpdateSeasonAsync(seriesId, versionId, 1, new UpdateEpisodeFileRequest(ReleaseGroup: "NEW"), default);

        Assert.Equal(3, edit.Value!.Edited);
        await using var fresh = _database.CreateContext();
        Assert.Equal(4, await fresh.EpisodeFiles.CountAsync());
        Assert.Equal(["S01E01", "S01E03", "S01E05"], (await fresh.History.OrderBy(h => h.Id).ToListAsync()).Select(h => h.Data["episode"]));
    }

    private async Task<(int SeriesId, int VersionId)> SeedAsync()
    {
        await using var db = _database.CreateContext();
        var root = new RootFolder { Path = "/data/tv", Kind = MediaKind.Series };
        var profile = new QualityProfile { Name = "1080p", PreferredLanguage = "en", Cutoff = TestData.BlurayQualityId };
        if (!await db.QualityDefinitions.AnyAsync(q => q.Id == TestData.BlurayQualityId))
        {
            db.QualityDefinitions.Add(new QualityDefinition { Id = TestData.BlurayQualityId, Name = "Bluray-1080p", Source = QualitySource.Bluray, Resolution = 1080 });
        }

        var series = new Bigarr.Domain.Tv.Series { TvdbId = 81189, Title = "Breaking Bad", SortTitle = "breaking bad", DefaultRootFolder = root };
        var version = new SeriesVersion { Series = series, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = "Breaking Bad" };
        db.Seasons.Add(new Season { Series = series, SeasonNumber = 1 });
        db.SeriesVersions.Add(version);
        await db.SaveChangesAsync();
        foreach (var number in new[] { 1, 3, 5 })
        {
            AddEpisode(series.Id, version.Id, number, $"S01E0{number}.mkv");
        }

        return (series.Id, version.Id);
    }

    private void AddEpisode(int seriesId, int versionId, int number, string? file)
    {
        using var db = _database.CreateContext();
        var episode = new Episode { SeriesId = seriesId, SeasonId = db.Seasons.Single().Id, SeasonNumber = 1, EpisodeNumber = number, Title = $"Episode {number}" };
        db.EpisodeTargets.Add(new EpisodeTarget
        {
            VersionId = versionId,
            Episode = episode,
            EpisodeFile = file is null ? null : new EpisodeFile { VersionId = versionId, RelativePath = file, SeasonNumber = 1, QualityId = TestData.BlurayQualityId },
        });
        db.SaveChanges();
    }

    /// <summary>Runs a write once, just before the first statement that reads targets.</summary>
    private sealed class BeforeTargets(Action write) : DbCommandInterceptor
    {
        private Action? _write = write;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"EpisodeTargets\"", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _write, null)?.Invoke();
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Collects SQLite's plan of every statement that reads targets.</summary>
    private sealed class QueryPlans : DbCommandInterceptor
    {
        public List<string> Steps { get; } = [];

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("\"EpisodeTargets\"", StringComparison.Ordinal))
            {
                return result;
            }

            await using var explain = command.Connection!.CreateCommand();
            explain.Transaction = command.Transaction;
            explain.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
            foreach (DbParameter parameter in command.Parameters)
            {
                var copy = explain.CreateParameter();
                (copy.ParameterName, copy.Value) = (parameter.ParameterName, parameter.Value);
                explain.Parameters.Add(copy);
            }

            await using var plan = await explain.ExecuteReaderAsync(cancellationToken);
            while (await plan.ReadAsync(cancellationToken))
            {
                Steps.Add(plan.GetString(3));
            }

            return result;
        }
    }
}
