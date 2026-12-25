using System.Net;
using Bigarr.Api.Features.SeriesFilms;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Library;
using Bigarr.Domain.Metadata;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.SeriesFilms;

/// <summary>The TMDB lookups of the detection run side by side: each special still gets its own film, or its own failure.</summary>
public sealed class SeriesFilmLookupTests
{
    [Fact]
    public async Task A_failed_search_leaves_its_special_for_the_next_refresh_and_the_others_get_their_own_film()
    {
        var tmdb = new SlowTmdb { FailsOn = "Film 3" };
        using var factory = new Factory(tmdb);
        var seriesId = await SeedAsync(factory, specials: SeriesFilmService.MaxTitleSearches + 1);

        var specials = await DetectAsync(factory, seriesId);

        // The third search failed and is retried later; the eleventh special is over the cap of a pass, as before.
        Assert.Equal([1001, 1002, null, 1004, 1005, 1006, 1007, 1008, 1009, 1010, null], specials.Select(e => e.MovieTmdbId));
        Assert.Null(specials[2].MovieCheckedAt);
        Assert.All(specials.Take(10).Where(e => e.EpisodeNumber != 3), e => Assert.NotNull(e.MovieCheckedAt));
        Assert.InRange(tmdb.MostAtOnce, 2, SeriesFilmService.ParallelLookups);

        tmdb.FailsOn = null;
        Assert.Equal(1003, (await DetectAsync(factory, seriesId))[2].MovieTmdbId);
    }

    private static async Task<int> SeedAsync(BigarrApiFactory factory, int specials)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var series = new Bigarr.Domain.Tv.Series { Title = "Show", SortTitle = "show", TvdbId = 1, DefaultRootFolder = new RootFolder { Path = "/shows", Kind = MediaKind.Series } };
        var season = new Season { Series = series, SeasonNumber = 0 };
        db.Episodes.AddRange(Enumerable.Range(1, specials).Select(n => new Episode { Series = series, Season = season, Title = $"Film {n}", SeasonNumber = 0, EpisodeNumber = n, Runtime = 100 }));
        await db.SaveChangesAsync();
        return series.Id;
    }

    private static async Task<List<Episode>> DetectAsync(BigarrApiFactory factory, int seriesId)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SeriesFilmService>().DetectAsync(seriesId, CancellationToken.None);
        return await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Episodes.AsNoTracking()
            .Where(e => e.SeriesId == seriesId).OrderBy(e => e.EpisodeNumber).ToListAsync();
    }

    private sealed class Factory(IMetadataProvider provider) : BigarrApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton(provider));
        }
    }

    /// <summary>Knows "Film N" as TMDB film 1000 + N. Earlier films answer later, so answers come out of order.</summary>
    private sealed class SlowTmdb : IMetadataProvider
    {
        private readonly Lock _gate = new();
        private int _running;

        public string? FailsOn { get; set; }

        public int MostAtOnce { get; private set; }

        public string Name => "slow";

        public async Task<IReadOnlyList<MovieMetadata>> SearchAsync(string query, int? year, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                MostAtOnce = Math.Max(MostAtOnce, ++_running);
            }

            var number = int.Parse(query.Split(' ')[^1], System.Globalization.CultureInfo.InvariantCulture);
            await Task.Delay(20 * (12 - number), cancellationToken);
            lock (_gate)
            {
                _running--;
            }

            return query == FailsOn
                ? throw new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable)
                : [new MovieMetadata { TmdbId = 1000 + number, Title = $"Film {number}", Runtime = 100 }];
        }

        public Task<MovieMetadata?> GetMovieAsync(int tmdbId, CancellationToken cancellationToken) => Task.FromResult<MovieMetadata?>(null);

        public Task<MovieMetadata?> GetMovieByImdbIdAsync(string imdbId, CancellationToken cancellationToken) => Task.FromResult<MovieMetadata?>(null);
    }
}
