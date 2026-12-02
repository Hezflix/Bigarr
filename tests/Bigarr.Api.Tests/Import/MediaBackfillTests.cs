using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Infrastructure.Media;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Indexers;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ParserQuality = Bigarr.Parsing.Qualities.Quality;

namespace Bigarr.Api.Tests.Import;

/// <summary>
/// The hourly backfill takes the first files without media info. A file ffprobe cannot read used to stay among the
/// first ones for ever, so once a batch of them sat at the lowest ids no other file was ever probed.
/// </summary>
public sealed class MediaBackfillTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-backfill-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Fact]
    public async Task Unreadable_files_do_not_hold_the_backfill_back()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var files = await SeedAsync(factory, 3);
        reader.Broken.Add(files[0].Path);
        reader.Broken.Add(files[1].Path);

        var first = await BackfillAsync(factory, batchSize: 2);
        Assert.Equal(0, first.Probed);
        Assert.Equal(3, first.Remaining);
        Assert.Equal([files[0].Path, files[1].Path], reader.Calls);

        reader.Calls.Clear();
        var second = await BackfillAsync(factory, batchSize: 2);
        Assert.Equal(1, second.Probed);
        Assert.Equal(2, second.Remaining);
        Assert.Equal([files[2].Path], reader.Calls);

        reader.Calls.Clear();
        clock.Advance(TimeSpan.FromHours(23));
        await BackfillAsync(factory, batchSize: 2);
        Assert.Empty(reader.Calls);

        clock.Advance(TimeSpan.FromHours(2));
        await BackfillAsync(factory, batchSize: 2);
        Assert.Equal([files[0].Path, files[1].Path], reader.Calls);
    }

    [Fact]
    public async Task A_file_missing_from_disk_is_recorded_as_tried_too()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var files = await SeedAsync(factory, 3);
        File.Delete(files[0].Path);
        File.Delete(files[1].Path);

        var first = await BackfillAsync(factory, batchSize: 2);
        Assert.Equal(0, first.Probed);
        Assert.Empty(reader.Calls);

        var second = await BackfillAsync(factory, batchSize: 2);
        Assert.Equal(1, second.Probed);
        Assert.Equal([files[2].Path], reader.Calls);

        File.WriteAllBytes(files[0].Path, new byte[16]);
        reader.Calls.Clear();
        clock.Advance(TimeSpan.FromHours(25));
        var third = await BackfillAsync(factory, batchSize: 2);
        Assert.Equal(1, third.Probed);
        Assert.Equal(1, third.Remaining);
        Assert.Equal([files[0].Path], reader.Calls);
    }

    [Fact]
    public async Task The_media_info_taken_from_an_arr_is_replaced_by_the_probe_and_kept_when_the_probe_reads_nothing()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var files = await SeedAsync(factory, 2, fromArr: true);
        reader.Broken.Add(files[1].Path);

        var pass = await BackfillAsync(factory, batchSize: 10);
        Assert.Equal(1, pass.Probed);
        Assert.Equal(1, pass.Remaining);
        Assert.Equal([files[0].Path, files[1].Path], reader.Calls);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var probed = await db.MediaFiles.AsNoTracking().SingleAsync(f => f.Id == files[0].Id);
            Assert.False(probed.MediaInfoFromArr);
            Assert.Equal("h264", probed.MediaInfo!.VideoCodec);
            Assert.Equal(1080, probed.MediaInfo.Height);

            var kept = await db.MediaFiles.AsNoTracking().SingleAsync(f => f.Id == files[1].Id);
            Assert.True(kept.MediaInfoFromArr);
            Assert.Equal("x265", kept.MediaInfo!.VideoCodec);
            Assert.Equal(2160, kept.MediaInfo.Height);
            Assert.Equal(Start.UtcDateTime, kept.MediaInfoTriedAt);
        }

        // A file with no media info at all goes before one that already shows the arr's.
        var bare = await SeedAsync(factory, 1);
        clock.Advance(TimeSpan.FromHours(25));
        reader.Calls.Clear();
        await BackfillAsync(factory, batchSize: 1);
        Assert.Equal([bare[0].Path], reader.Calls);
    }

    [Fact]
    public async Task Episode_files_get_their_share_of_the_batch_while_film_files_are_pending()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var films = await SeedAsync(factory, 6);
        var episodes = await SeedEpisodesAsync(factory, 6);

        var pass = await BackfillAsync(factory, batchSize: 4);
        Assert.Equal(4, pass.Probed);
        Assert.Equal(8, pass.Remaining);
        Assert.Equal([films[0].Path, films[1].Path, episodes[0], episodes[1]], reader.Calls);

        // Four of each left and a batch of ten: each kind gets all it has, nothing waits.
        reader.Calls.Clear();
        var rest = await BackfillAsync(factory, batchSize: 10);
        Assert.Equal(8, rest.Probed);
        Assert.Equal(0, rest.Remaining);
        Assert.Equal(4, reader.Calls.Count(episodes.Contains));
    }

    [Fact]
    public async Task Reading_a_film_now_replaces_what_it_shows_and_keeps_it_when_the_file_cannot_be_read()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var files = await SeedAsync(factory, 2, fromArr: true);
        using var client = await Bigarr.Api.Tests.Quality.QualityTestClient.LoginAsync(factory);

        var response = await client.PostAsync($"/api/v1/movies/{await MovieIdOfAsync(factory, files[0].Id)}/mediainfo", null);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ReadMediaInfoResponse>();
        Assert.Equal(new ReadMediaInfoResponse(true, 1, 1), result);
        Assert.Equal([files[0].Path], reader.Calls);

        // Read again while the file cannot be read: what it shows stays, the attempt is recorded.
        reader.Calls.Clear();
        reader.Broken.Add(files[0].Path);
        var again = await client.PostAsync($"/api/v1/movies/{await MovieIdOfAsync(factory, files[0].Id)}/mediainfo", null);
        Assert.Equal(new ReadMediaInfoResponse(true, 1, 0), await again.Content.ReadFromJsonAsync<ReadMediaInfoResponse>());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var file = await db.MediaFiles.AsNoTracking().SingleAsync(f => f.Id == files[0].Id);
        Assert.False(file.MediaInfoFromArr);
        Assert.Equal("h264", file.MediaInfo!.VideoCodec);
        Assert.Equal(Start.UtcDateTime, file.MediaInfoTriedAt);

        // The other film was not touched.
        var other = await db.MediaFiles.AsNoTracking().SingleAsync(f => f.Id == files[1].Id);
        Assert.True(other.MediaInfoFromArr);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/movies/999999/mediainfo", null)).StatusCode);
    }

    [Fact]
    public async Task Reading_a_series_now_covers_every_file_or_only_the_episodes_asked()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        using var factory = new BackfillApiFactory(clock, reader);
        var (seriesId, episodes) = await SeedSeriesAsync(factory, 3);
        using var client = await Bigarr.Api.Tests.Quality.QualityTestClient.LoginAsync(factory);

        var some = await client.PostAsJsonAsync($"/api/v1/series/{seriesId}/mediainfo", new ReadSeriesMediaInfoRequest([episodes[1].EpisodeId]));
        some.EnsureSuccessStatusCode();
        Assert.Equal(new ReadMediaInfoResponse(true, 1, 1), await some.Content.ReadFromJsonAsync<ReadMediaInfoResponse>());
        Assert.Equal([episodes[1].Path], reader.Calls);

        reader.Calls.Clear();
        var all = await client.PostAsJsonAsync($"/api/v1/series/{seriesId}/mediainfo", new ReadSeriesMediaInfoRequest(null));
        Assert.Equal(new ReadMediaInfoResponse(true, 3, 3), await all.Content.ReadFromJsonAsync<ReadMediaInfoResponse>());
        Assert.Equal(episodes.Select(e => e.Path), reader.Calls);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/series/999999/mediainfo", new ReadSeriesMediaInfoRequest(null))).StatusCode);
    }

    [Fact]
    public async Task A_film_file_read_again_gets_its_tracks_languages_when_its_name_says_multi_or_gives_none()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        reader.AudioLanguages.AddRange(["French", "English"]);
        using var factory = new BackfillApiFactory(clock, reader);
        var files = await SeedAsync(factory, 3);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var seeded = await db.MediaFiles.OrderBy(f => f.Id).ToListAsync();
            (seeded[0].OriginalReleaseTitle, seeded[0].Languages) = ("Backfill.Film.2026.MULTI.VFF.1080p.BluRay.x264-GRP", ["French"]);
            (seeded[1].OriginalReleaseTitle, seeded[1].Languages) = ("Backfill.Film.2026.FRENCH.1080p.BluRay.x264-GRP", ["French"]);
            await db.SaveChangesAsync();
        }

        await BackfillAsync(factory, batchSize: 10);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var read = await db.MediaFiles.AsNoTracking().OrderBy(f => f.Id).Select(f => f.Languages).ToListAsync();
            Assert.Equal(["French", "English"], read[0]); // MULTI: completed by the tracks
            Assert.Equal(["French"], read[1]); // the name's language: the tracks do not add to it
            Assert.Equal(["French", "English"], read[2]); // no language at all: the tracks'
        }

        // Read again on demand, with the tracks now untagged: nothing is removed.
        reader.AudioLanguages.Clear();
        using var client = await Bigarr.Api.Tests.Quality.QualityTestClient.LoginAsync(factory);
        (await client.PostAsync($"/api/v1/movies/{await MovieIdOfAsync(factory, files[0].Id)}/mediainfo", null)).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.Equal(["French", "English"], (await db.MediaFiles.AsNoTracking().SingleAsync(f => f.Id == files[0].Id)).Languages);
        }
    }

    [Fact]
    public async Task An_episode_file_read_again_gets_its_tracks_languages_when_its_name_says_multi()
    {
        var clock = new MutableTimeProvider(Start);
        var reader = new FakeMediaInfoReader();
        reader.AudioLanguages.AddRange(["French", "English"]);
        using var factory = new BackfillApiFactory(clock, reader);
        var (seriesId, _) = await SeedSeriesAsync(factory, 3);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var seeded = await db.EpisodeFiles.OrderBy(f => f.Id).ToListAsync();
            (seeded[0].OriginalReleaseTitle, seeded[0].Languages) = ("Read.Show.S01E01.MULTi.1080p.WEB.H264-GRP", ["French"]);
            (seeded[1].OriginalReleaseTitle, seeded[1].Languages) = ("Read.Show.S01E02.1080p.WEB.H264-GRP", ["Japanese"]);

            // A pack's file: its own name has no MULTi, the pack's release name has.
            var pack = new Bigarr.Domain.Acquisition.Grab { ReleaseTitle = "Read.Show.2010.S01.COMPLETE.MULTi.VFF.1080p.WEBRip.x265-KFL" };
            db.Grabs.Add(pack);
            await db.SaveChangesAsync();
            (seeded[2].OriginalReleaseTitle, seeded[2].Languages, seeded[2].GrabId) = ("Read.Show.S01E03.1080p.WEBRip.x265-KFL", ["French"], pack.Id);
            await db.SaveChangesAsync();
        }

        using var client = await Bigarr.Api.Tests.Quality.QualityTestClient.LoginAsync(factory);
        (await client.PostAsJsonAsync($"/api/v1/series/{seriesId}/mediainfo", new ReadSeriesMediaInfoRequest(null))).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var read = await db.EpisodeFiles.AsNoTracking().OrderBy(f => f.Id).Select(f => f.Languages).ToListAsync();
            Assert.Equal(["French", "English"], read[0]);
            Assert.Equal(["Japanese"], read[1]); // languages already there and no MULTI: left as they are
            Assert.Equal(["French", "English"], read[2]); // the pack it came from says MULTi
        }
    }

    private static async Task<int> MovieIdOfAsync(BigarrApiFactory factory, int fileId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        return await db.MediaFiles.Where(f => f.Id == fileId).Select(f => f.Version.MovieId).SingleAsync();
    }

    /// <summary>A series with one version and <paramref name="count"/> episodes, each with its own file on disk.</summary>
    private async Task<(int SeriesId, List<(int EpisodeId, string Path)> Episodes)> SeedSeriesAsync(BigarrApiFactory factory, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var profile = await db.QualityProfiles.FirstAsync(p => p.Kind == ProfileKind.Series);
        var root = await RootAsync(db);
        var series = new Bigarr.Domain.Tv.Series { TvdbId = 970_101, Title = "Read Show", SortTitle = "read show", DefaultRootFolder = root };
        var season = new Season { Series = series, SeasonNumber = 1 };
        var version = new SeriesVersion { Series = series, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = "Read Show (2026)" };
        db.Series.Add(series);
        db.SeriesVersions.Add(version);

        var seeded = new List<(Episode Episode, string Path)>();
        for (var i = 1; i <= count; i++)
        {
            var episode = new Episode { Series = series, Season = season, TvdbId = 970_200 + i, SeasonNumber = 1, EpisodeNumber = i, Title = $"Episode {i}" };
            var file = new EpisodeFile { Version = version, RelativePath = $"Season 01/Read.Show.S01E{i:00}.mkv", SeasonNumber = 1, Size = 16, QualityId = ParserQuality.Bluray1080p.Id };
            db.Episodes.Add(episode);
            db.EpisodeTargets.Add(new EpisodeTarget { Version = version, Episode = episode, EpisodeFile = file });
            var path = Path.Combine(_root, version.FolderName, file.RelativePath);
            seeded.Add((episode, path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, new byte[16]);
        }

        await db.SaveChangesAsync();
        return (series.Id, seeded.Select(s => (s.Episode.Id, s.Path)).ToList());
    }

    private static async Task<BackfillResponse> BackfillAsync(BigarrApiFactory factory, int batchSize)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MediaMaintenance>().BackfillAsync(batchSize, CancellationToken.None);
    }

    /// <summary>Film files without media info (or with the one an arr gave), in id order, each one an empty file on disk.</summary>
    private async Task<List<(int Id, string Path)>> SeedAsync(BigarrApiFactory factory, int count, bool fromArr = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var profile = await db.QualityProfiles.FirstAsync();
        var root = await RootAsync(db);

        var first = await db.Movies.CountAsync();
        var seeded = new List<(MediaFile File, string Path)>();
        for (var i = first; i < first + count; i++)
        {
            var title = $"Backfill Film {i}";
            var movie = new Movie
            {
                TmdbId = 960_000 + i,
                Title = title,
                SortTitle = SortTitle.Build(title),
                Year = 2026,
                TmdbStatus = MovieStatus.Released,
                DefaultRootFolder = root,
            };
            var version = new MovieVersion
            {
                Movie = movie,
                Name = "1080p",
                IsDefault = true,
                Monitored = true,
                QualityProfile = profile,
                RootFolder = root,
                FolderName = $"{title} (2026)",
                MinimumAvailability = MinimumAvailability.Released,
            };
            var file = new MediaFile
            {
                RelativePath = $"{title}.mkv",
                Size = 16,
                QualityId = ParserQuality.Bluray1080p.Id,
                MediaInfo = fromArr ? new MediaInfo { VideoCodec = "x265", Width = 3840, Height = 2160 } : null,
                MediaInfoFromArr = fromArr,
            };
            version.File = file;
            movie.Versions.Add(version);
            db.Movies.Add(movie);
            var path = Path.Combine(_root, version.FolderName, file.RelativePath);
            seeded.Add((file, path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, new byte[16]);
        }

        await db.SaveChangesAsync();
        return seeded.OrderBy(s => s.File.Id).Select(s => (s.File.Id, s.Path)).ToList();
    }

    /// <summary>Episode files without media info, in id order, under one series version, each one an empty file on disk.</summary>
    private async Task<List<string>> SeedEpisodesAsync(BigarrApiFactory factory, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var profile = await db.QualityProfiles.FirstAsync(p => p.Kind == ProfileKind.Series);
        var root = await RootAsync(db);
        var series = new Bigarr.Domain.Tv.Series { TvdbId = 970_001, Title = "Backfill Show", SortTitle = "backfill show", DefaultRootFolder = root };
        var version = new SeriesVersion { Series = series, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = "Backfill Show (2026)" };
        db.Series.Add(series);
        db.SeriesVersions.Add(version);

        var seeded = new List<(EpisodeFile File, string Path)>();
        for (var i = 1; i <= count; i++)
        {
            var file = new EpisodeFile { Version = version, RelativePath = $"Season 01/Backfill.Show.S01E{i:00}.mkv", SeasonNumber = 1, Size = 16, QualityId = ParserQuality.Bluray1080p.Id };
            db.EpisodeFiles.Add(file);
            var path = Path.Combine(_root, version.FolderName, file.RelativePath);
            seeded.Add((file, path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, new byte[16]);
        }

        await db.SaveChangesAsync();
        return seeded.OrderBy(s => s.File.Id).Select(s => s.Path).ToList();
    }

    private async Task<RootFolder> RootAsync(BigarrDbContext db)
    {
        if (await db.RootFolders.FirstOrDefaultAsync(r => r.Path == _root) is { } existing)
        {
            return existing;
        }

        var root = new RootFolder { Path = _root };
        db.RootFolders.Add(root);
        return root;
    }

    private sealed class BackfillApiFactory(TimeProvider time, FakeMediaInfoReader reader) : BigarrApiFactory(null, null, deleteOnDispose: true, time)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IMediaInfoReader>();
                services.AddSingleton<IMediaInfoReader>(reader);
            });
        }
    }

    /// <summary>Reads nothing from the paths in <see cref="Broken"/>, a small answer from any other, and remembers what it was asked.</summary>
    private sealed class FakeMediaInfoReader : IMediaInfoReader
    {
        public HashSet<string> Broken { get; } = [];

        public List<string> Calls { get; } = [];

        /// <summary>The tagged audio tracks every readable file answers with.</summary>
        public List<string> AudioLanguages { get; } = [];

        public bool IsAvailable => true;

        public Task<MediaInfo?> ReadAsync(string path, string? releaseTitle, CancellationToken ct)
        {
            Calls.Add(path);
            return Task.FromResult<MediaInfo?>(Broken.Contains(path) ? null : new MediaInfo { VideoCodec = "h264", Width = 1920, Height = 1080, AudioLanguages = [.. AudioLanguages] });
        }

        public Task<RawProbe> ProbeAsync(string path, CancellationToken ct) => Task.FromResult(RawProbe.Ok("{}"));
    }
}
