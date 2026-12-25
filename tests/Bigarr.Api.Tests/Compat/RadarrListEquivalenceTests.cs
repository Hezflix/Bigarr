using System.Net;
using System.Text.Json;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Compat.CompatTestHelpers;

namespace Bigarr.Api.Tests.Compat;

/// <summary>
/// <c>/movie</c> and <c>/calendar</c> read their own query and the remembered <see cref="FileFormatMatches"/>;
/// <c>/movie/{id}</c> loads the whole film and matches its file every time. Both must give the same line, custom formats
/// in the same order, through the edits that could leave a remembered match, name or score stale.
/// </summary>
public sealed class RadarrListEquivalenceTests
{
    [Fact]
    public async Task A_list_line_is_the_line_read_by_id_through_every_edit()
    {
        using var factory = new ConfiguredBigarrApiFactory(null, null, time: new MutableTimeProvider(new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero)));
        var session = await SessionAsync(factory);
        await WantedEquivalenceTests.SeedAsync(factory);
        var (all, _) = await KeyClientAsync(factory, session, "list-all", "all");
        var (one, _) = await KeyClientAsync(factory, session, "list-default", "default");

        // The seed's profiles score its formats, so the comparison sees every kind of verdict.
        var files = (await AssertSameAsync(all)).Where(r => r.GetProperty("hasFile").GetBoolean()).Select(r => r.GetProperty("movieFile")).ToList();
        Assert.Contains(files, f => f.GetProperty("customFormats").GetArrayLength() > 1);
        Assert.Contains(files, f => f.GetProperty("customFormatScore").GetInt32() > 0);
        Assert.Contains(files, f => f.GetProperty("customFormatScore").GetInt32() < 0);
        Assert.Contains(files, f => f.GetProperty("qualityCutoffNotMet").GetBoolean());
        Assert.Contains(files, f => !f.GetProperty("qualityCutoffNotMet").GetBoolean());

        // A key that sees fewer files forgets none of the others' matches.
        var matches = factory.Services.GetRequiredService<FileFormatMatches>();
        Assert.Equal(files.Count, matches.Count);
        Assert.True((await AssertSameAsync(one)).Count < await CountAsync(factory));
        Assert.Equal(files.Count, matches.Count);

        // A rename changes no match, only the name shown; new specifications change what files match.
        await WantedEquivalenceTests.EditAsync(factory, async db =>
        {
            (await db.CustomFormats.SingleAsync(f => f.Name == "French")).Name = "VF";
            (await db.CustomFormats.SingleAsync(f => f.Name == "Tier")).SpecificationsJson =
                WantedEquivalenceTests.Specifications("""{ "name": "Tier", "specifications": [ { "name": "Groups", "implementation": "ReleaseGroupSpecification", "fields": { "value": "^(FLUX|NTb|GRP)$" } } ] }""");
        });
        await AssertSameAsync(all);

        // Scores and cutoffs live on the profile.
        await WantedEquivalenceTests.EditAsync(factory, async db =>
        {
            var hd = await db.QualityProfiles.Include(p => p.FormatScores).SingleAsync(p => p.Name == "HD scored");
            hd.CutoffFormatScore = 60;
            foreach (var score in hd.FormatScores)
            {
                score.Score += 7;
            }
        });
        await AssertSameAsync(all);
    }

    /// <summary>Every line of the list and of two months of calendar against <c>/movie/{id}</c>, as raw JSON. Returns the list.</summary>
    private static async Task<List<JsonElement>> AssertSameAsync(HttpClient key)
    {
        var list = (await (await key.GetAsync("/radarr/api/v3/movie")).ReadJsonAsync()).EnumerateArray().ToList();
        var byId = new Dictionary<int, string>();
        foreach (var row in list)
        {
            var id = row.GetProperty("id").GetInt32();
            var response = await key.GetAsync($"/radarr/api/v3/movie/{id}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            byId[id] = await response.Content.ReadAsStringAsync();
            Assert.Equal(byId[id], row.GetRawText());
        }

        var calendar = (await (await key.GetAsync("/radarr/api/v3/calendar?start=2026-10-01&end=2026-11-30&unmonitored=true")).ReadJsonAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(calendar);
        Assert.All(calendar, row => Assert.Equal(byId[row.GetProperty("id").GetInt32()], row.GetRawText()));
        return list;
    }

    private static async Task<int> CountAsync(ConfiguredBigarrApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Bigarr.Api.Infrastructure.Persistence.BigarrDbContext>().MovieVersions.CountAsync();
    }
}
