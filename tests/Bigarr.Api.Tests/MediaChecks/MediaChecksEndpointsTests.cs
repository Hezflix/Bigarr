using System.Net;
using System.Text.Json;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Quality;

namespace Bigarr.Api.Tests.MediaChecks;

/// <summary>The four lists answer an admin, read their options from the query, and refuse an anonymous caller.</summary>
public sealed class MediaChecksEndpointsTests
{
    [Fact]
    public async Task The_lists_answer_an_admin_and_not_an_anonymous_caller()
    {
        using var factory = new BigarrApiFactory();
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/media-checks/season-codecs")).StatusCode);

        using var client = await QualityTestClient.LoginAsync(factory);
        foreach (var path in new[] { "season-codecs", "season-groups", "series-codecs", "season-gaps" })
        {
            using var body = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/media-checks/{path}"));
            Assert.Equal(0, body.RootElement.GetProperty("items").GetArrayLength());
        }

        using var popular = JsonDocument.Parse(await client.GetStringAsync("/api/v1/media-checks/popular-h264?minVotes=5000&years=5"));
        Assert.Equal(5000, popular.RootElement.GetProperty("minVotes").GetInt32());
        Assert.Equal(0, popular.RootElement.GetProperty("items").GetArrayLength());
    }
}
