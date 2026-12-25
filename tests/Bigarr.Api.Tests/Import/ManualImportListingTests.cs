using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Infrastructure.Downloads.Mock;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.SeriesFilms;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Movies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;
using ParserQuality = Bigarr.Parsing.Qualities.Quality;

namespace Bigarr.Api.Tests.Import;

/// <summary>Which film the manual import (and the import of a torrent added by hand) gives a file, and what its versions say.</summary>
public sealed class ManualImportListingTests : IDisposable
{
    private const string MatrixFile = "The.Matrix.1999.2160p.BluRay.x265-GRP.mkv";
    private const string InceptionFile = "Inception.2010.1080p.BluRay.x264-GRP.mkv";

    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-listing-lib-").FullName;
    private readonly string _downloads = Directory.CreateTempSubdirectory("bigarr-listing-dl-").FullName;

    public void Dispose()
    {
        TryDelete(_root);
        TryDelete(_downloads);
    }

    [Fact]
    public async Task A_folder_of_several_films_gives_each_file_its_own_film_and_versions()
    {
        await using var app = new BigarrApiFactory();
        var client = await ClientAsync(app);
        var (hd, uhd) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, _root);
        var matrix = await AddMovieAsync(client, 603, hd, root.Id);
        var matrixHd = matrix.Versions.Single();
        var matrixUhd = await AddVersionAsync(client, matrix.Id, new AddVersionRequest("4k", VersionMode.Managed, uhd));
        var inception = await AddMovieAsync(client, 27205, hd, root.Id);
        await AddMovieAsync(client, 16320, hd, root.Id); // Serenity (2005)
        await EditAsync(app, async db =>
        {
            var version = await db.MovieVersions.SingleAsync(v => v.Id == matrixHd.Id);
            version.File = new MediaFile { RelativePath = "The Matrix (1999).mkv", Size = 4096, QualityId = ParserQuality.Bluray1080p.Id };
            db.Movies.Add(new Movie { TmdbId = 900_002, Title = "Serenity", SortTitle = "serenity", Year = 2019, DefaultRootFolderId = root.Id });
        });
        Touch(MatrixFile, "The.Matrix.1999.720p.BluRay.x264-GRP.mkv", InceptionFile, "Serenity.German.DL.720p.BluRay.x264-GRP.mkv", "Some.Unknown.Film.2011.1080p.BluRay.x264-GRP.mkv");

        // An unknown film id is ignored: the titles decide.
        var files = (await ListAsync(client, "&movieId=999999")).Files.ToDictionary(f => f.Name);

        Assert.Equal(5, files.Count);
        var better = files[MatrixFile];
        Assert.Equal(matrix.Id, better.MovieId);
        Assert.Equal(matrixUhd.Id, better.VersionId);
        Assert.Equal([(matrixHd.Id, false), (matrixUhd.Id, true)], better.Versions.Select(v => (v.VersionId, v.Approved)));

        // No version takes it: the default one is suggested, with the reason its file stays.
        var lower = files["The.Matrix.1999.720p.BluRay.x264-GRP.mkv"];
        Assert.Equal(matrixHd.Id, lower.VersionId);
        Assert.All(lower.Versions, v => Assert.False(v.Approved));
        Assert.Contains(lower.Versions.Single(v => v.VersionId == matrixHd.Id).Rejections, r => r.Contains("lower than the existing Bluray-1080p", StringComparison.Ordinal));

        var other = files[InceptionFile];
        Assert.Equal(inception.Id, other.MovieId);
        Assert.Equal(inception.Versions.Single().Id, other.VersionId);
        Assert.True(Assert.Single(other.Versions).Approved);

        AssertUnmatched(files["Serenity.German.DL.720p.BluRay.x264-GRP.mkv"], "Several movies in the library match 'Serenity' and the release has no year");
        AssertUnmatched(files["Some.Unknown.Film.2011.1080p.BluRay.x264-GRP.mkv"], "No movie in the library matches 'Some Unknown Film'");
    }

    [Fact]
    public async Task The_film_of_the_grab_wins_over_the_film_asked_and_a_grab_of_an_episode_goes_by_title()
    {
        await using var app = new BigarrApiFactory();
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var showsFolder = Directory.CreateDirectory(Path.Combine(_root, "shows")).FullName;
        var (films, shows) = await SeriesFilmFlowTests.RootsAsync(client, Path.Combine(_root, "films"), showsFolder);
        var matrix = await AddMovieAsync(client, 603, hd, films.Id);
        var inception = await AddMovieAsync(client, 27205, hd, films.Id);
        await SeriesFilmFlowTests.AddSeriesAsync(client, 81189, shows.Id);
        Touch(InceptionFile);
        var ofFilm = new Grab { ReleaseTitle = "Inception.2010.1080p.BluRay.x264-GRP", GrabbedAt = DateTime.UtcNow };
        var ofEpisode = new Grab { ReleaseTitle = "Inception.2010.1080p.BluRay.x264-GRP", GrabbedAt = DateTime.UtcNow };
        await EditAsync(app, async db =>
        {
            ofFilm.AddTarget(await db.MovieVersions.SingleAsync(v => v.MovieId == matrix.Id));
            ofEpisode.AddTarget(await db.EpisodeTargets.OrderBy(t => t.Id).FirstAsync());
            db.Grabs.AddRange(ofFilm, ofEpisode);
        });

        var asked = Assert.Single((await ListAsync(client, $"&movieId={matrix.Id}")).Files);
        Assert.Equal(matrix.Id, asked.MovieId);
        Assert.Equal(matrix.Versions.Single().Id, Assert.Single(asked.Versions).VersionId);

        var grabbed = Assert.Single((await ListAsync(client, $"&grabId={ofFilm.Id}&movieId={inception.Id}")).Files);
        Assert.Equal(matrix.Id, grabbed.MovieId);
        Assert.Equal(matrix.Versions.Single().Id, grabbed.VersionId);

        var byTitle = Assert.Single((await ListAsync(client, $"&grabId={ofEpisode.Id}")).Files);
        Assert.Equal(inception.Id, byTitle.MovieId);
        Assert.Equal(inception.Versions.Single().Id, byTitle.VersionId);
    }

    [Fact]
    public async Task A_film_deleted_while_its_files_are_matched_is_a_reason_not_a_crash()
    {
        var gate = new DeleteAfterFilmsRead();
        await using var app = new GatedFactory(gate);
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, _root);
        var matrix = await AddMovieAsync(client, 603, hd, root.Id);
        var inception = await AddMovieAsync(client, 27205, hd, root.Id);
        Touch(MatrixFile, InceptionFile);

        gate.Arm(() => DeleteFilmAsync(app, matrix.Id));
        var files = (await ListAsync(client)).Files.ToDictionary(f => f.Name);
        Assert.True(gate.Fired);
        AssertUnmatched(files[MatrixFile], "The Matrix was removed from the library during the listing");
        Assert.Equal(inception.Id, files[InceptionFile].MovieId);

        // The same for a torrent added by hand, matched by its title when it is imported.
        var downloadClient = await AddMockClientAsync(client, "Mock deleted film");
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa3";
        var state = app.Services.GetRequiredService<MockDownloadClientState>();
        state.Add(hash, "Inception.2010.1080p.BluRay.x264-SPARKS", downloadClient.Category, 10L * 1024 * 1024 * 1024, paused: false);
        try
        {
            state.Complete(hash);
            gate.Arm(() => DeleteFilmAsync(app, inception.Id));
            var failed = await WaitForQueueRowAsync(client, r => r.DownloadId == hash && r.State == GrabState.ImportFailed, "import failed");
            Assert.True(gate.Fired);
            Assert.Contains(failed.StatusMessages, m => m.Title == ImportService.FailedMessageTitle && m.Messages[0] == "Inception was removed from the library during the import");
        }
        finally
        {
            state.Remove(hash, deleteFiles: true);
        }
    }

    private static void AssertUnmatched(ManualImportFileResponse file, string reason)
    {
        Assert.Null(file.MovieId);
        Assert.Null(file.VersionId);
        Assert.Empty(file.Versions);
        Assert.Equal(reason, file.MatchReason);
    }

    private void Touch(params string[] names)
    {
        foreach (var name in names)
        {
            File.WriteAllBytes(Path.Combine(_downloads, name), new byte[1024]);
        }
    }

    private async Task<ManualImportResponse> ListAsync(HttpClient client, string more = "")
    {
        var response = await client.GetAsync($"/api/v1/manualimport?path={Uri.EscapeDataString(_downloads)}{more}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ManualImportResponse>(Json))!;
    }

    private static async Task EditAsync(BigarrApiFactory app, Func<BigarrDbContext, Task> edit)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        await edit(db);
        await db.SaveChangesAsync();
    }

    private static Task DeleteFilmAsync(BigarrApiFactory app, int movieId) =>
        EditAsync(app, db => db.Movies.Where(m => m.Id == movieId).ExecuteDeleteAsync());

    private sealed class GatedFactory(IInterceptor gate) : BigarrApiFactory(null, null)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<BigarrDbContext>(options => options.AddInterceptors(gate)));
        }
    }

    /// <summary>Runs an action once, between a context's read of every film and its next read of films.</summary>
    private sealed class DeleteAfterFilmsRead : DbCommandInterceptor
    {
        private Func<Task>? _action;
        private DbContext? _reader;

        public bool Fired { get; private set; }

        public void Arm(Func<Task> action)
        {
            (_reader, Fired) = (null, false);
            _action = action;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_action is not { } action || !command.CommandText.Contains("FROM \"Movies\"", StringComparison.Ordinal))
            {
                return result;
            }

            if (_reader is not null && ReferenceEquals(_reader, eventData.Context))
            {
                _action = null;
                await action();
                Fired = true;
            }
            else if (command.CommandText.Contains("\"AlternativeTitles\"", StringComparison.Ordinal) && !command.CommandText.Contains("WHERE", StringComparison.Ordinal))
            {
                _reader = eventData.Context;
            }

            return result;
        }
    }
}
