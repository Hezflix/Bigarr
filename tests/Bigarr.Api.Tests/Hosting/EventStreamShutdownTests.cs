using System.Net;
using Bigarr.Api.Tests.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Hosting;

/// <summary>
/// An open event stream must not hold the shutdown: the web server waits for open requests before the app stops, and
/// the container kills the app after 10 s. Each test stops its own app.
/// </summary>
public sealed class EventStreamShutdownTests
{
    [Theory]
    [InlineData("/api/v1/queue/events")]
    [InlineData("/api/v1/events")]
    public async Task An_open_event_stream_ends_when_the_app_stops(string route)
    {
        await using var factory = new BigarrApiFactory();
        var client = await ClientAsync(factory);

        // The whole response: it only completes once the stream ends.
        var response = client.GetAsync(route);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(response.IsCompleted);

        factory.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        using var ended = await response.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
    }
}
