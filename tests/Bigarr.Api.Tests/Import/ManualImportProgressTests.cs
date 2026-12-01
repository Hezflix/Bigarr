using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Tests.Auth;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Import;

/// <summary>The counter behind the manual import button: files done out of those asked, while the import runs.</summary>
public sealed class ManualImportProgressTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    [Fact]
    public void A_scope_counts_each_file_and_forgets_the_import_when_it_ends()
    {
        var progress = new ManualImportProgress();
        var id = Guid.NewGuid();

        using (var counter = progress.Start(id, 3))
        {
            Assert.Equal(new ManualImportProgressResponse(0, 3), progress.Get(id));
            counter.Advance();
            counter.Advance();
            Assert.Equal(new ManualImportProgressResponse(2, 3), progress.Get(id));
        }

        Assert.Null(progress.Get(id));
    }

    [Fact]
    public void An_import_without_an_id_counts_nothing()
    {
        var progress = new ManualImportProgress();
        using var counter = progress.Start(null, 2);
        counter.Advance();
        Assert.Null(progress.Get(Guid.Empty));
    }

    [Fact]
    public async Task The_progress_of_an_import_is_known_only_while_it_runs()
    {
        var client = await ClientAsync(factory);
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/manualimport/progress/{id}")).StatusCode);

        var missing = Path.Combine(Path.GetTempPath(), $"bigarr-missing-{id:N}.mkv");
        var films = await client.PostAsJsonAsync("/api/v1/manualimport", new ManualImportRequest([new ManualImportItemRequest(missing, 1), new ManualImportItemRequest(missing, 1)], ProgressId: id), Json);
        Assert.Equal(HttpStatusCode.OK, films.StatusCode);
        Assert.Equal(2, (await films.Content.ReadFromJsonAsync<List<ManualImportResultResponse>>(Json))!.Count);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/manualimport/progress/{id}")).StatusCode);

        var episodes = await client.PostAsJsonAsync("/api/v1/manualimport/series", new SeriesManualImportRequest([new SeriesManualImportItemRequest(missing, 1, [1])], ProgressId: id), Json);
        Assert.Equal(HttpStatusCode.OK, episodes.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/manualimport/progress/{id}")).StatusCode);
    }
}
