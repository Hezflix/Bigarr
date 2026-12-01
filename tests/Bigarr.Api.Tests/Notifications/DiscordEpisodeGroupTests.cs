using Bigarr.Api.Features.Notifications.Discord;
using Bigarr.Domain.Events;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Notifications;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Tests.Notifications;

/// <summary>
/// A season pack's episode imports gathered into one Discord message: what gathers them (the grab, else the season,
/// Discord only), and the message they make.
/// </summary>
public sealed class DiscordEpisodeGroupTests
{
    private static readonly SeriesRef Show = new(
        3,
        81189,
        1396,
        "tt0903747",
        "Breaking Bad",
        2008,
        SeriesType.Standard,
        "A chemistry teacher turns to crime.",
        ["Drama", "Crime"],
        [new ImageRef(ImageType.Poster, "https://image.tmdb.org/t/p/original/poster.jpg")]);

    private static readonly SeriesVersionRef Version = new(12, "1080p", true, true, "Series 1080p", "/tv/Breaking Bad (2008)");

    private static readonly ReleaseRef Pack = new("Breaking.Bad.S01.1080p.BluRay.x264-DEMAND", "Bluray-1080p", "Mock", 6_000_000_000, "DEMAND");

    [Fact]
    public void Only_Discord_episode_imports_gather_by_their_grab_else_by_their_season()
    {
        var discord = Endpoint(WebhookFormat.Discord);
        Assert.Equal("episodeImported:12:grab:9", WebhookRouting.GroupKey(discord, Import(1, 1)));
        Assert.Equal(WebhookRouting.GroupKey(discord, Import(1, 1)), WebhookRouting.GroupKey(discord, Import(1, 2)));
        Assert.Equal("episodeImported:12:season:2", WebhookRouting.GroupKey(discord, Import(2, 1) with { GrabId = null, Manual = true }));

        Assert.Null(WebhookRouting.GroupKey(Endpoint(WebhookFormat.Sonarr), Import(1, 1)));
        Assert.Null(WebhookRouting.GroupKey(Endpoint(WebhookFormat.Bigarr), Import(1, 1)));
        Assert.Null(WebhookRouting.GroupKey(discord, new EpisodeGrabbed(Show, Version, [Episode(1, 1)], Pack, 9, "qBittorrent", "QBittorrent", "ABC")));
        Assert.Null(WebhookRouting.GroupKey(discord, null));
    }

    [Fact]
    public void Gathered_imports_make_one_embed_titled_by_the_season()
    {
        var imports = new[] { Import(1, 3), Import(1, 1), Import(1, 2, quality: "Bluray-720p") };

        var embed = Assert.Single(DiscordWebhook.Payload(imports, null)!.Embeds!);

        Assert.Equal("Breaking Bad - Season 1 (1x01–1x03)", embed.Title);
        Assert.Equal("3 Episodes Imported", embed.Description);
        Assert.Equal((int)DiscordColor.Success, embed.Color);
        Assert.Equal("Mixed", Field(embed, "Quality"));
        Assert.Equal("5.6 GB", Field(embed, "Size"));
        Assert.Equal("DEMAND", Field(embed, "Group"));
        Assert.Equal("1x01 Episode 1\n1x02 Episode 2\n1x03 Episode 3", Field(embed, "Episodes"));
        Assert.Equal("```Breaking.Bad.S01.1080p.BluRay.x264-DEMAND```", Field(embed, "Release"));
        Assert.Equal("https://image.tmdb.org/t/p/original/poster.jpg", embed.Thumbnail!.Url);
    }

    [Fact]
    public void Upgrades_are_counted_and_seasons_named_when_a_pack_spans_several()
    {
        var upgraded = Import(2, 1) with { PreviousFiles = [new FileRef(1, "/old.mkv", "HDTV-720p", 1)] };
        var embed = Assert.Single(DiscordWebhook.Payload([Import(1, 1), upgraded], null)!.Embeds!);
        Assert.Equal("Breaking Bad - Seasons 1, 2", embed.Title);
        Assert.Equal("2 Episodes Imported (1 upgraded)", embed.Description);

        var allUpgraded = Assert.Single(DiscordWebhook.Payload([upgraded, upgraded with { Episodes = [Episode(2, 2)] }], null)!.Embeds!);
        Assert.Equal("2 Episodes Upgraded", allUpgraded.Description);
        Assert.Equal((int)DiscordColor.Upgrade, allUpgraded.Color);
        Assert.Equal("Breaking Bad - Season 2 (2x01–2x02)", allUpgraded.Title);
    }

    [Fact]
    public void A_long_season_lists_what_fits_and_counts_the_rest()
    {
        var imports = Enumerable.Range(1, 80).Select(n => Import(1, n) with { Episodes = [Episode(1, n) with { Title = $"An episode with a rather long title, number {n}" }] }).ToList();

        var episodes = Field(Assert.Single(DiscordWebhook.Payload(imports, null)!.Embeds!), "Episodes")!;

        Assert.True(episodes.Length <= DiscordWebhook.FieldValueLimit, $"{episodes.Length} characters");
        Assert.StartsWith("1x01 An episode", episodes, StringComparison.Ordinal);
        var listed = episodes.Split('\n').Length - 1;
        Assert.EndsWith($"... and {80 - listed} more", episodes, StringComparison.Ordinal);
    }

    [Fact]
    public void One_import_alone_looks_as_it_always_did()
    {
        var single = Import(1, 1);
        Assert.Equal(DiscordWebhook.Serialize(DiscordWebhook.Payload(single, null)!), DiscordWebhook.Serialize(DiscordWebhook.Payload([single], null)!));
        Assert.Null(DiscordWebhook.Payload([], null));
    }

    private static NotificationEndpoint Endpoint(WebhookFormat format) => new() { Name = "Endpoint", Url = "https://example.org", Format = format };

    private static EpisodeRef Episode(int season, int number) => new(100 + (season * 100) + number, season, number, $"Episode {number}");

    private static EpisodeFileImported Import(int season, int number, string quality = "Bluray-1080p") => new(
        Show,
        Version,
        [Episode(season, number)],
        new FileRef(1000 + number, $"/tv/Breaking Bad (2008)/Season {season}/E{number:00}.mkv", quality, 2_000_000_000, ReleaseGroup: "DEMAND"),
        null,
        Pack,
        9,
        false,
        "hardlink");

    private static string? Field(DiscordEmbed embed, string name) => embed.Fields?.FirstOrDefault(f => f.Name == name)?.Value;
}
