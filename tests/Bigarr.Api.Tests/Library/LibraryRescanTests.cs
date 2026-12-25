using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Quality;
using Bigarr.Api.Infrastructure.Metadata.Fixtures;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Library;
using Bigarr.Domain.Metadata;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bigarr.Api.Tests.Library;

/// <summary>A rescan asks the metadata provider only about folders that changed, or whose name no longer leads to their film.</summary>
public sealed class LibraryRescanTests : IDisposable
{
    private const string Matrix = "The Matrix (1999)";
    private const string MatrixFile = "The.Matrix.1999.1080p.BluRay.x264-GRP.mkv";
    private const string Interstellar = "Interstellar (2014) {tmdb-157336}";
    private const string Inception = "Inception (2010) {imdb-tt1375666}";

    private readonly SqliteTestDatabase _database = new();
    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-rescan-").FullName;
    private readonly RecordingProvider _provider = new();

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Unchanged_folders_are_not_asked_about_again_even_when_the_provider_is_down()
    {
        await FirstScanAsync();
        Assert.Equal(["The Matrix", "tmdb:157336", "tt1375666"], _provider.Calls.Order(StringComparer.Ordinal));
        var before = await SnapshotAsync();

        _provider.Down = true;
        var progress = await ScanAsync();

        Assert.Empty(_provider.Calls);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal((3, 3, 0), (progress.FoldersTotal, progress.FoldersProcessed, progress.Unmapped));
    }

    [Fact]
    public async Task Only_the_folder_that_changed_is_asked_about()
    {
        await FirstScanAsync();

        Video(Matrix, MatrixFile, 8192);
        await ScanAsync();
        Assert.Equal(["The Matrix"], _provider.Calls);
        Assert.Contains($"603|{Matrix}|{MatrixFile}|8192", await SnapshotAsync());

        Video(Matrix, "The.Matrix.1999.2160p.UHD.BluRay.x265-GRP.mkv");
        var added = await ScanAsync();
        Assert.Equal(["The Matrix"], _provider.Calls);
        Assert.Equal((0, 1, 1), (added.MoviesAdded, added.VersionsAdded, added.FilesAdded));

        await ScanAsync();
        Assert.Empty(_provider.Calls);

        File.Delete(Path.Combine(_root, Matrix, MatrixFile));
        await ScanAsync();
        Assert.Equal(["The Matrix"], _provider.Calls);

        Directory.Move(Path.Combine(_root, Interstellar), Path.Combine(_root, "Interstellar (2014)"));
        await ScanAsync();
        Assert.Equal(["Interstellar", "The Matrix"], _provider.Calls.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string, Action<Movie>> Doubts => new()
    {
        { Matrix, m => m.Title = m.OriginalTitle = "Another Film" },
        { Matrix, m => m.Year = 2000 },
        { Matrix, m => m.TmdbStatus = MovieStatus.Deleted },
        { Interstellar, m => m.TmdbId = 1 },
        { Inception, m => m.ImdbId = "tt0000001" },
    };

    [Theory]
    [MemberData(nameof(Doubts), DisableDiscoveryEnumeration = true)]
    public async Task A_folder_whose_name_no_longer_leads_to_its_film_is_asked_about(string folder, Action<Movie> change)
    {
        await FirstScanAsync();
        await using (var db = _database.CreateContext())
        {
            change(await db.Movies.SingleAsync(m => m.Versions.Any(v => v.FolderName == folder)));
            await db.SaveChangesAsync();
        }

        await ScanAsync();

        Assert.Single(_provider.Calls);
    }

    [Fact]
    public async Task A_folder_last_seen_unmapped_is_asked_about_until_the_provider_answers()
    {
        await FirstScanAsync();
        await using (var db = _database.CreateContext())
        {
            var rootId = (await db.RootFolders.SingleAsync()).Id;
            db.UnmappedFolders.Add(new UnmappedFolder { RootFolderId = rootId, RelativePath = Matrix, Reason = UnmappedReason.MetadataError });
            await db.SaveChangesAsync();
        }

        _provider.Down = true;
        Assert.Equal(1, (await ScanAsync()).Unmapped);

        _provider.Down = false;
        Assert.Equal(0, (await ScanAsync()).Unmapped);
        Assert.Equal(["The Matrix"], _provider.Calls);

        await ScanAsync();
        Assert.Empty(_provider.Calls);
        await using var after = _database.CreateContext();
        Assert.False(await after.UnmappedFolders.AnyAsync());
    }

    [Fact]
    public async Task A_folder_two_films_hold_is_asked_about()
    {
        await FirstScanAsync();
        await using (var db = _database.CreateContext())
        {
            var held = await db.MovieVersions.AsNoTracking().Include(v => v.File).SingleAsync(v => v.FolderName == Matrix);
            var other = await db.Movies.SingleAsync(m => m.TmdbId == 157336);
            db.MovieVersions.Add(new MovieVersion
            {
                MovieId = other.Id,
                Name = "wrong",
                QualityProfileId = held.QualityProfileId,
                RootFolderId = held.RootFolderId,
                FolderName = Matrix,
                File = new MediaFile { RelativePath = "Second.mkv", Size = 4096, QualityId = held.File!.QualityId },
            });
            await db.SaveChangesAsync();
        }

        Video(Matrix, "Second.mkv");
        await ScanAsync();

        Assert.Equal(["The Matrix"], _provider.Calls);
    }

    private async Task FirstScanAsync()
    {
        Video(Matrix, MatrixFile);
        Video(Interstellar, "Interstellar.2014.1080p.WEB-DL.DDP5.1.H.264-GRP.mkv");
        Video(Inception, "Inception.2010.1080p.BluRay.x264-GRP.mkv");
        await using (var db = _database.CreateContext())
        {
            await new QualitySeeder(db, NullLogger<QualitySeeder>.Instance).RunAsync(default);
            db.RootFolders.Add(new RootFolder { Path = _root, Kind = MediaKind.Movies });
            await db.SaveChangesAsync();
        }

        Assert.Equal(3, (await ScanAsync()).MoviesAdded);
    }

    /// <summary>One scan; <see cref="RecordingProvider.Calls"/> then holds what it asked.</summary>
    private async Task<ScanProgress> ScanAsync()
    {
        _provider.Calls.Clear();
        await using var db = _database.CreateContext();
        var rootId = (await db.RootFolders.SingleAsync()).Id;
        var progress = new ScanProgress(rootId);
        await new LibraryScanner(db, _provider, TimeProvider.System, NullLogger<LibraryScanner>.Instance).ScanAsync(rootId, progress, default);
        return progress;
    }

    private async Task<List<string>> SnapshotAsync()
    {
        await using var db = _database.CreateContext();
        return await db.MovieVersions.OrderBy(v => v.Id).Select(v => $"{v.Movie.TmdbId}|{v.FolderName}|{v.File!.RelativePath}|{v.File.Size}").ToListAsync();
    }

    private void Video(string folder, string file, int size = 4096)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        File.WriteAllBytes(Path.Combine(dir, file), new byte[size]);
    }

    /// <summary>The fixture catalogue, with every question written down.</summary>
    private sealed class RecordingProvider : IMetadataProvider
    {
        private readonly FixtureMetadataProvider _fixtures = new();

        public List<string> Calls { get; } = [];

        public bool Down { get; set; }

        public string Name => "recording";

        public Task<MovieMetadata?> GetMovieAsync(int tmdbId, CancellationToken cancellationToken)
        {
            Record($"tmdb:{tmdbId}");
            return _fixtures.GetMovieAsync(tmdbId, cancellationToken);
        }

        public Task<MovieMetadata?> GetMovieByImdbIdAsync(string imdbId, CancellationToken cancellationToken)
        {
            Record(imdbId);
            return _fixtures.GetMovieByImdbIdAsync(imdbId, cancellationToken);
        }

        public Task<IReadOnlyList<MovieMetadata>> SearchAsync(string query, int? year, CancellationToken cancellationToken)
        {
            Record(query);
            return _fixtures.SearchAsync(query, year, cancellationToken);
        }

        private void Record(string call)
        {
            Calls.Add(call);
            if (Down)
            {
                throw new HttpRequestException("The provider is down.");
            }
        }
    }
}
