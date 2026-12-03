using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Quality;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Movies;

namespace Bigarr.Api.Tests.Library;

public sealed class LibraryTitleQueryTests
{
    private static LibraryTitleRow Row(int id, string title, int? year = null, params string[] alternatives) =>
        new(LibraryItemKind.Movie, id, title, year, [.. alternatives]);

    private static LibraryTitleRow Show(int id, string title, int? year = null, params string[] alternatives) =>
        new(LibraryItemKind.Series, id, title, year, [.. alternatives]);

    private static readonly LibraryTitleRow[] Rows =
    [
        Row(1, "The Matrix", 1999, "Matrix"),
        Row(2, "The Matrix Reloaded", 2003),
        Row(3, "Blade Runner", 1982),
        Row(4, "Blade Runner 2049", 2017),
        Row(5, "Amélie", 2001),
        Row(6, "Spirited Away", 2001, "Le Voyage de Chihiro"),
        Row(7, "Schindler's List", 1993),
        Row(8, "Alien", 1979),
        Row(9, "Alien", 1992),
        Row(10, "Aliens", 1986),
        Row(11, "La Reine des neiges", 2013, "Frozen"),
        Row(12, "La Reine des neiges 2", 2019),
        Row(13, "L'Amour ouf", 2024),
        Row(14, "The Lord of the Rings", 2001),
    ];

    private static List<int> Ids(string term, int limit = 10) =>
        [.. LibraryTitleQuery.Parse(term)!.Rank(Rows, limit).Select(r => r.Id)];

    [Fact]
    public void An_exact_title_comes_before_titles_that_start_with_it()
    {
        Assert.Equal([1, 2], Ids("the matrix"));
        Assert.Equal([1, 2], Ids("matrix"));
    }

    [Fact]
    public void Case_accents_and_punctuation_do_not_count()
    {
        Assert.Equal([5], Ids("AMELIE"));
        Assert.Equal([7], Ids("schindlers"));
        Assert.Equal([7], Ids("schindler's list"));
    }

    [Fact]
    public void Every_word_must_start_a_word_of_the_title_in_any_order()
    {
        Assert.Equal([3, 4], Ids("bla run"));
        Assert.Equal([3, 4], Ids("runner blade"));
        Assert.Empty(Ids("blade matrix"));
    }

    [Fact]
    public void A_trailing_year_narrows_unless_it_is_part_of_the_title()
    {
        Assert.Equal([8], Ids("alien 1979"));
        Assert.Equal([9], Ids("alien (1992)"));
        Assert.Equal([4], Ids("blade runner 2049"));
        Assert.Empty(Ids("alien 2001"));
    }

    [Fact]
    public void An_alternative_title_matches_and_says_which_one()
    {
        var result = Assert.Single(LibraryTitleQuery.Parse("voyage chihiro")!.Rank(Rows, 10));
        Assert.Equal(6, result.Id);
        Assert.Equal("Le Voyage de Chihiro", result.MatchedTitle);

        // The main title wins when both match: no alternative is reported.
        Assert.Null(LibraryTitleQuery.Parse("matrix")!.Rank(Rows, 10)[0].MatchedTitle);
    }

    [Fact]
    public void Same_titles_rank_by_title_then_newest_first_and_the_limit_applies()
    {
        Assert.Equal([9, 8, 10], Ids("alien"));
        Assert.Equal([9, 8], Ids("alien", limit: 2));
    }

    [Fact]
    public void A_typo_still_finds_the_title()
    {
        Assert.Equal([11, 12], Ids("reine des neigs"));
        Assert.Equal([3, 4], Ids("blade runenr"));
        Assert.Equal([6], Ids("spirted away"));
        Assert.Equal([5], Ids("amelei"));
    }

    [Fact]
    public void Typo_hits_rank_after_strict_hits()
    {
        var rows = new[] { Row(1, "Chihuahua Story"), Row(2, "Chihiro"), Row(3, "Chihirro Days") };
        var ids = LibraryTitleQuery.Parse("chihiro")!.Rank(rows, 10).Select(r => r.Id).ToList();
        Assert.Equal([2, 3], ids);
    }

    [Fact]
    public void Short_words_take_no_typos_and_longer_ones_a_bounded_number()
    {
        Assert.Empty(Ids("mtx"));
        Assert.Empty(Ids("blade rnnr"));
        // Two slips in a long word are forgiven, three are not.
        Assert.Equal([7], Ids("schndlrs list"));
        Assert.Empty(Ids("sckndlxrs list"));
    }

    [Fact]
    public void A_leading_article_does_not_count_when_it_is_typed_or_left_out()
    {
        // Typed but not in the title.
        Assert.Equal(1, Ids("the matrix")[0]);
        Assert.Contains(2, Ids("the matrix"));
        // Left out: the exact title ranks above the sequel that starts with it, which plain word matching tied.
        Assert.Equal([11, 12], Ids("reine des neiges"));
        Assert.Equal([14], Ids("lord of the rings"));
        Assert.Equal([14], Ids("lord rings"));
    }

    [Fact]
    public void A_space_left_out_or_added_is_forgiven_and_elisions_split()
    {
        Assert.Equal([11, 12], Ids("lareine des neiges"));
        Assert.Equal([13], Ids("lamour ouf"));
        Assert.Equal([13], Ids("amour"));
        Assert.Equal([13], Ids("l'amour ouf"));
        Assert.Equal([13], Ids("l amour ouf"));
        Assert.Equal([7], Ids("schindlers"));
    }

    [Fact]
    public void A_typo_in_an_alternative_title_names_it()
    {
        var result = Assert.Single(LibraryTitleQuery.Parse("voyage de chihirro")!.Rank(Rows, 10));
        Assert.Equal(6, result.Id);
        Assert.Equal("Le Voyage de Chihiro", result.MatchedTitle);
    }

    [Fact]
    public void Films_and_series_rank_in_one_list_a_better_series_before_a_weaker_film()
    {
        var rows = new[] { Row(1, "Breaking Away", 1979), Show(1, "Breaking Bad", 2008), Row(2, "Breaking Bad Habits", 2015), Show(2, "Bad Sisters", 2022) };

        var found = LibraryTitleQuery.Parse("breaking bad")!.Rank(rows, 10);

        // The exact series first, then the film that starts with the term; "Breaking Away" lacks "bad".
        Assert.Equal([(LibraryItemKind.Series, 1), (LibraryItemKind.Movie, 2)], found.Select(r => (r.Kind, r.Id)));
    }

    [Fact]
    public void The_limit_counts_films_and_series_together()
    {
        var rows = new[] { Row(1, "Dune", 2021), Show(1, "Dune Messiah", 2026), Row(2, "Dune Part Two", 2024) };

        var found = LibraryTitleQuery.Parse("dune")!.Rank(rows, 2);

        Assert.Equal([(LibraryItemKind.Movie, 1), (LibraryItemKind.Series, 1)], found.Select(r => (r.Kind, r.Id)));
    }

    [Fact]
    public void On_a_tie_the_preferred_kind_goes_first()
    {
        var rows = new[] { Row(1, "Fargo", 1996), Show(1, "Fargo", 2014) };
        LibraryItemKind[] Kinds(LibraryItemKind? prefer) => [.. LibraryTitleQuery.Parse("fargo")!.Rank(rows, 10, prefer).Select(r => r.Kind)];

        Assert.Equal([LibraryItemKind.Series, LibraryItemKind.Movie], Kinds(LibraryItemKind.Series));
        Assert.Equal([LibraryItemKind.Movie, LibraryItemKind.Series], Kinds(LibraryItemKind.Movie));
        // No preference: the title, then the newer year.
        Assert.Equal([LibraryItemKind.Series, LibraryItemKind.Movie], Kinds(null));
    }

    [Fact]
    public void The_preference_never_beats_a_better_match()
    {
        var rows = new[] { Row(1, "Fargo", 1996), Show(1, "Fargo Stories", 2014) };

        var found = LibraryTitleQuery.Parse("fargo")!.Rank(rows, 10, LibraryItemKind.Series);

        Assert.Equal([LibraryItemKind.Movie, LibraryItemKind.Series], found.Select(r => r.Kind));
    }

    [Fact]
    public void A_blank_term_is_no_query()
    {
        Assert.Null(LibraryTitleQuery.Parse(null));
        Assert.Null(LibraryTitleQuery.Parse("  - "));
    }
}

public sealed class LibrarySearchEndpointTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [Fact]
    public async Task Finds_library_films_by_title_and_alternative_title_and_nothing_outside_the_library()
    {
        var client = factory.CreateClientWithCookies();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = BigarrApiFactory.AdminUsername, password = BigarrApiFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

        var profiles = await client.GetFromJsonAsync<List<QualityProfileSummary>>("/api/v1/qualityprofiles", Json);
        var profileId = profiles!.Single(p => p.Name == QualitySeeder.HdProfileName).Id;
        var root = await client.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(Directory.CreateTempSubdirectory("bigarr-search-").FullName));
        var rootId = (await root.Content.ReadFromJsonAsync<RootFolderResponse>(Json))!.Id;
        foreach (var tmdbId in new[] { 129, 194 })
        {
            var added = await client.PostAsJsonAsync("/api/v1/movies", new AddMovieRequest(tmdbId, profileId, rootId));
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        }

        var chihiro = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=chihiro", Json);
        var spirited = Assert.Single(chihiro!.Items);
        Assert.Equal(("Spirited Away", 2001, LibraryItemKind.Movie), (spirited.Title, spirited.Year, spirited.Kind));
        Assert.Equal("Le Voyage de Chihiro", spirited.MatchedTitle);

        // Only series asked for: the film is not one.
        var seriesOnly = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=chihiro&kind=series", Json);
        Assert.Empty(seriesOnly!.Items);
        var moviesOnly = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=chihiro&kind=movie&prefer=series", Json);
        Assert.Equal(spirited.Id, Assert.Single(moviesOnly!.Items).Id);

        // A typo comes through the endpoint.
        var typo = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=voyage%20de%20chihirro", Json);
        var found = Assert.Single(typo!.Items);
        Assert.Equal(("Spirited Away", "Le Voyage de Chihiro"), (found.Title, found.MatchedTitle));

        // The original title is read too, though it is not among the alternative titles.
        var original = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=" + Uri.EscapeDataString("千と千尋の神隠し"), Json);
        var viaOriginal = Assert.Single(original!.Items);
        Assert.Equal(("Spirited Away", "千と千尋の神隠し"), (viaOriginal.Title, viaOriginal.MatchedTitle));

        var amelie = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=amelie%202001", Json);
        Assert.Equal("Amélie", Assert.Single(amelie!.Items).Title);

        // In the catalogue, not in the library.
        var matrix = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=matrix", Json);
        Assert.Empty(matrix!.Items);

        var blank = await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=", Json);
        Assert.Empty(blank!.Items);
    }
}
