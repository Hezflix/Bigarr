using System.Diagnostics;
using Bigarr.Api.Infrastructure.Metadata.Tmdb;

namespace Bigarr.Api.Tests.Metadata;

/// <summary>Only a scan waits for the pace of the app's TMDB requests, and only for the folders it reads ahead.</summary>
public sealed class TmdbTrafficTests
{
    private readonly TmdbTraffic _traffic = new(TimeProvider.System);

    [Fact]
    public async Task Read_ahead_keeps_the_pace_all_requests_share()
    {
        for (var i = 0; i < 10; i++)
        {
            await PageAsync();
        }

        var clock = Stopwatch.StartNew();
        await ScanAsync(new TaskCompletionSource().Task);

        Assert.True(clock.Elapsed > TimeSpan.FromMilliseconds(200), $"left after {clock.Elapsed}");
    }

    [Fact]
    public void A_page_and_a_folder_whose_turn_has_come_never_wait()
    {
        for (var i = 0; i < 200; i++)
        {
            Assert.True(PageAsync().IsCompletedSuccessfully);
            Assert.True(ScanAsync(Task.CompletedTask).IsCompletedSuccessfully);
        }
    }

    [Fact]
    public async Task Read_ahead_leaves_at_once_when_its_turn_comes()
    {
        for (var i = 0; i < 200; i++)
        {
            await PageAsync();
        }

        var turn = new TaskCompletionSource();
        var ahead = ScanAsync(turn.Task);
        Assert.False(ahead.IsCompleted);
        turn.SetResult();

        await ahead.WaitAsync(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task After_a_429_the_scan_waits_as_long_as_asked_then_goes_one_at_a_time()
    {
        _traffic.Limited(TimeSpan.FromMilliseconds(300));
        var clock = Stopwatch.StartNew();
        var turn = new TaskCompletionSource();
        var ahead = ScanAsync(turn.Task);

        Assert.True(PageAsync().IsCompletedSuccessfully);
        await ScanAsync(Task.CompletedTask);
        Assert.True(clock.Elapsed > TimeSpan.FromMilliseconds(250), $"left after {clock.Elapsed}");

        await Task.Delay(100);
        Assert.False(ahead.IsCompleted);
        turn.SetResult();
        await ahead;
    }

    private Task PageAsync() => _traffic.BeforeRequestAsync(default);

    private async Task ScanAsync(Task turn)
    {
        TmdbTraffic.MarkAsScan(turn);
        await _traffic.BeforeRequestAsync(default);
    }
}
