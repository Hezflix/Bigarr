using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Quality;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Library;
using Bigarr.Domain.Metadata;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bigarr.Api.Tests.Library;

/// <summary>The scan asks about the next folders while it stores the current one, and ends as if it had asked one at a time.</summary>
public sealed class LibraryScanAheadTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-ahead-").FullName;
    private readonly Provider _provider = new();

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Films_are_stored_in_folder_order_and_each_is_asked_about_once()
    {
        Films(30);
        _provider.Before = (n, ct) => Task.Delay(n % 3 == 0 ? 30 : 1, ct); // Answers come back out of order.

        var progress = await ScanAsync();

        Assert.Equal((30, 30, 30, 0), (progress.FoldersProcessed, progress.MoviesAdded, progress.FilesAdded, progress.Unmapped));
        Assert.Equal(Enumerable.Range(1, 30), await StoredAsync());
        Assert.Equal(30, _provider.Asked.Count);
        Assert.InRange(_provider.MostAtOnce, 2, ScanAhead.Depth + 1);
    }

    [Fact]
    public async Task A_lookup_that_fails_ahead_is_asked_again_at_its_turn()
    {
        Films(40);
        _provider.Before = (n, _) => n is 5 or 6 or 7 && _provider.TimesAsked(n) == 1 ? throw new HttpRequestException("429") : Task.Delay(5);

        var progress = await ScanAsync();

        Assert.Equal((40, 0), (progress.MoviesAdded, progress.Unmapped));
        Assert.Equal(Enumerable.Range(1, 40), await StoredAsync());
        Assert.Equal(43, _provider.Asked.Count);
    }

    [Fact]
    public async Task A_provider_that_is_down_is_asked_one_folder_at_a_time()
    {
        Films(30);
        _provider.Before = (_, _) => throw new HttpRequestException("down");

        var progress = await ScanAsync();

        Assert.Equal((0, 30), (progress.MoviesAdded, progress.Unmapped));
        Assert.InRange(_provider.Asked.Count, 30, 30 + ScanAhead.Depth);
        await using var db = _database.CreateContext();
        Assert.All(await db.UnmappedFolders.ToListAsync(), u => Assert.Equal((UnmappedReason.MetadataError, "down"), (u.Reason, u.Detail)));
    }

    [Fact]
    public async Task Two_folders_of_one_film_make_one_film_with_two_versions()
    {
        Video("Film 1 (2001) {tmdb-1}");
        Video("Film 1 (2001) {tmdb-1} 4K");

        var progress = await ScanAsync();

        Assert.Equal((1, 2), (progress.MoviesAdded, progress.VersionsAdded));
    }

    [Fact]
    public async Task Folders_that_hold_no_video_or_vanish_are_reported_as_before()
    {
        Films(3);
        Directory.CreateDirectory(Path.Combine(_root, "Film 0 (2001) {tmdb-50}"));
        Directory.CreateDirectory(Path.Combine(_root, "Film 01 (2001) {tmdb-51}"));
        _provider.Before = (n, _) =>
        {
            if (n == 1)
            {
                Directory.Delete(Path.Combine(_root, Name(3)), recursive: true);
            }

            return Task.CompletedTask;
        };

        var progress = await ScanAsync();

        Assert.Equal((5, 2, 3), (progress.FoldersProcessed, progress.MoviesAdded, progress.Unmapped));
        Assert.DoesNotContain(_provider.Asked, n => n >= 50);
        await using var db = _database.CreateContext();
        Assert.Equal(
            [UnmappedReason.NoVideoFiles, UnmappedReason.NoVideoFiles, UnmappedReason.MetadataError],
            await db.UnmappedFolders.OrderBy(u => u.Id).Select(u => u.Reason).ToListAsync());
    }

    [Fact]
    public async Task A_cancelled_scan_stops_its_lookups_and_keeps_what_it_stored()
    {
        Films(20);
        using var cancel = new CancellationTokenSource();
        _provider.Before = (n, ct) => Task.Delay(n >= 5 ? Timeout.Infinite : 1, ct);
        var progress = new ScanProgress(1);

        var scan = ScanAsync(cancel.Token, progress);
        while (progress.FoldersProcessed < 4)
        {
            Assert.False(scan.IsCompleted);
            await Task.Delay(10);
        }

        Assert.NotEqual(0, _provider.UnderWay);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);

        Assert.Equal(0, _provider.UnderWay);
        Assert.Equal([1, 2, 3, 4], await StoredAsync());
        await using var db = _database.CreateContext();
        Assert.False(await db.UnmappedFolders.AnyAsync());
    }

    private static string Name(int n) => $"Film {n:00} (2001) {{tmdb-{n}}}";

    private void Films(int count)
    {
        for (var n = 1; n <= count; n++)
        {
            Video(Name(n));
        }
    }

    private void Video(string folder)
    {
        var path = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        File.WriteAllBytes(Path.Combine(path, "Film.2001.1080p.BluRay.x264-GRP.mkv"), new byte[16]);
    }

    private async Task<ScanProgress> ScanAsync(CancellationToken ct = default, ScanProgress? progress = null)
    {
        await using var db = _database.CreateContext();
        await new QualitySeeder(db, NullLogger<QualitySeeder>.Instance).RunAsync(default);
        var root = new RootFolder { Path = _root, Kind = MediaKind.Movies };
        db.RootFolders.Add(root);
        await db.SaveChangesAsync(default);
        progress ??= new ScanProgress(root.Id);
        await new LibraryScanner(db, _provider, TimeProvider.System, NullLogger<LibraryScanner>.Instance).ScanAsync(root.Id, progress, ct);
        return progress;
    }

    private async Task<List<int>> StoredAsync()
    {
        await using var db = _database.CreateContext();
        return await db.Movies.OrderBy(m => m.Id).Select(m => m.TmdbId).ToListAsync();
    }

    private sealed class Provider : IMetadataProvider
    {
        private readonly Lock _lock = new();

        public string Name => "counting";

        public Func<int, CancellationToken, Task> Before { get; set; } = (_, _) => Task.CompletedTask;

        public List<int> Asked { get; } = [];

        public int UnderWay { get; private set; }

        public int MostAtOnce { get; private set; }

        public int TimesAsked(int n)
        {
            lock (_lock)
            {
                return Asked.Count(a => a == n);
            }
        }

        public async Task<MovieMetadata?> GetMovieAsync(int tmdbId, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                Asked.Add(tmdbId);
                MostAtOnce = Math.Max(MostAtOnce, ++UnderWay);
            }

            try
            {
                await Before(tmdbId, cancellationToken);
                return new MovieMetadata { TmdbId = tmdbId, Title = $"Film {tmdbId}", Year = 2001 };
            }
            finally
            {
                lock (_lock)
                {
                    UnderWay--;
                }
            }
        }

        public Task<MovieMetadata?> GetMovieByImdbIdAsync(string imdbId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MovieMetadata>> SearchAsync(string query, int? year, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
