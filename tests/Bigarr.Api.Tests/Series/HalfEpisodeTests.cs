using Bigarr.Api.Infrastructure.Tv;
using Bigarr.Domain.Tv;

namespace Bigarr.Api.Tests.Series;

/// <summary>
/// Half episodes ("E21.5"): Sonarr's parser reads "Show E21.5" as S01E21, so the file took episode 21's place.
/// <see cref="SeriesNameParser"/> reads the half, <see cref="EpisodeMapper"/> finds the special it stands for.
/// </summary>
public sealed class HalfEpisodeTests
{
    private static readonly MappableSeries Anime = new(1, "Air Gear", SeriesType.Anime, EpisodeOrder.Tvdb, UseSceneNumbering: false);

    [Theory]
    [InlineData("[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv", 0, "21.5")]
    [InlineData("[Grp] Air Gear - E21.5 [1080p]", 0, "21.5")]
    [InlineData("[Grp] Air Gear Ep21.5 [1080p]", 0, "21.5")]
    [InlineData("[Elecman] Air Gear - 21.5 [DVDRIP][576p Multi].mkv", 0, "21.5")]
    [InlineData("Air.Gear.S01E21.5.1080p.WEB", 1, "21.5")]
    [InlineData("Air Gear S02E05.5 1080p", 2, "5.5")]
    public void A_half_episode_reads_as_a_special_number(string title, int season, string number)
    {
        var parsed = SeriesNameParser.ParseTitle(title);

        Assert.NotNull(parsed);
        Assert.True(parsed.Special);
        Assert.Empty(parsed.EpisodeNumbers);
        Assert.Equal([season], parsed.SeasonNumbers);
        Assert.Equal([decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture)], parsed.SpecialAbsoluteEpisodeNumbers);
    }

    [Theory]
    [InlineData("[Elecman] Air Gear E21 [DVDRIP][576p Multi].mkv", 1, 21)]
    [InlineData("Show.E05.5.1.AAC.1080p", 1, 5)]
    [InlineData("Show.S01E05.7.1.Atmos.1080p", 1, 5)]
    [InlineData("Show E05 DD5.1 1080p", 1, 5)]
    [InlineData("Show.S01E05.1080p.DD5.1", 1, 5)]
    public void A_whole_episode_and_audio_channels_stay_as_parsed(string title, int season, int episode)
    {
        var parsed = SeriesNameParser.ParseTitle(title);

        Assert.NotNull(parsed);
        Assert.False(parsed.Special);
        Assert.Equal([season], parsed.SeasonNumbers);
        Assert.Equal([episode], parsed.EpisodeNumbers);
    }

    [Fact]
    public void A_file_of_a_season_folder_keeps_its_half()
    {
        var parsed = SeriesNameParser.ParsePath("/downloads/Air Gear/Season 1/[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv");

        Assert.NotNull(parsed);
        Assert.Equal([0], parsed.SeasonNumbers);
        Assert.Equal([21.5m], parsed.SpecialAbsoluteEpisodeNumbers);
    }

    [Fact]
    public void The_special_titled_with_the_number_wins_and_episode_21_keeps_its_own_file()
    {
        var episodes = Season1(25);
        episodes.Add(Special(1, "Episode 21.5"));
        episodes.Add(Special(2, "Recap", airsBeforeSeason: 1, airsBeforeEpisode: 22));

        Assert.Equal(["S00E01"], Map("[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv", episodes));
        Assert.Equal(["S01E21"], Map("[Elecman] Air Gear E21 [DVDRIP][576p Multi].mkv", episodes));
    }

    [Fact]
    public void Without_a_title_the_special_airing_after_the_episode_is_taken()
    {
        var episodes = Season1(25);
        episodes.Add(Special(1, "Behind the Scenes", airsBeforeSeason: 1, airsBeforeEpisode: 10));
        episodes.Add(Special(2, "Recap", airsBeforeSeason: 1, airsBeforeEpisode: 22));

        Assert.Equal(["S00E02"], Map("[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv", episodes));
        Assert.Equal(["S00E02"], Map("Air.Gear.S01E21.5.1080p.WEB", episodes));
    }

    [Fact]
    public void After_the_last_episode_of_a_season_the_special_after_the_season_is_taken()
    {
        var episodes = Season1(25);
        episodes.Add(Special(1, "Recap", airsAfterSeason: 1));

        Assert.Equal(["S00E01"], Map("[Grp] Air Gear - 25.5 [1080p]", episodes));
    }

    [Fact]
    public void An_absolute_half_finds_its_episode_in_a_later_season()
    {
        var episodes = Season1(16);
        episodes.AddRange(Enumerable.Range(1, 12).Select(n => Episode(2, n, 16 + n)));
        episodes.Add(Special(1, "Recap", airsBeforeSeason: 2, airsBeforeEpisode: 6));

        Assert.Equal(["S00E01"], Map("[Grp] Air Gear - E21.5 [1080p]", episodes));
    }

    [Fact]
    public void No_matching_special_is_reported_never_episode_21()
    {
        var episodes = Season1(25);
        episodes.Add(Special(1, "Recap", airsBeforeSeason: 1, airsBeforeEpisode: 10));

        var mapping = EpisodeMapper.Map(SeriesNameParser.ParseTitle("[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv"), Anime, episodes, sceneSource: true);

        Assert.Equal(EpisodeMappingStatus.EpisodeNotFound, mapping.Status);
        Assert.Contains("21.5", mapping.Detail);
    }

    [Fact]
    public void Two_specials_in_the_same_place_are_ambiguous()
    {
        var episodes = Season1(25);
        episodes.Add(Special(1, "Recap", airsBeforeSeason: 1, airsBeforeEpisode: 22));
        episodes.Add(Special(2, "Picture drama", airsBeforeSeason: 1, airsBeforeEpisode: 22));

        var mapping = EpisodeMapper.Map(SeriesNameParser.ParseTitle("[Elecman] Air Gear E21.5 [DVDRIP][576p Multi].mkv"), Anime, episodes, sceneSource: true);

        Assert.Equal(EpisodeMappingStatus.Ambiguous, mapping.Status);
    }

    private static List<string> Map(string title, List<Episode> episodes)
    {
        var mapping = EpisodeMapper.Map(SeriesNameParser.ParseTitle(title), Anime, episodes, sceneSource: true);
        Assert.True(mapping.IsMapped, mapping.Detail);
        return mapping.Episodes.Select(e => $"S{e.SeasonNumber:00}E{e.EpisodeNumber:00}").ToList();
    }

    private static List<Episode> Season1(int count) => Enumerable.Range(1, count).Select(n => Episode(1, n, n)).ToList();

    private static Episode Episode(int season, int number, int absolute) =>
        new() { Id = (season * 1000) + number, SeriesId = 1, SeasonNumber = season, EpisodeNumber = number, AbsoluteEpisodeNumber = absolute, Title = $"Episode {absolute}" };

    private static Episode Special(int number, string title, int? airsBeforeSeason = null, int? airsBeforeEpisode = null, int? airsAfterSeason = null) =>
        new()
        {
            Id = number,
            SeriesId = 1,
            SeasonNumber = 0,
            EpisodeNumber = number,
            Title = title,
            AirsBeforeSeason = airsBeforeSeason,
            AirsBeforeEpisode = airsBeforeEpisode,
            AirsAfterSeason = airsAfterSeason,
        };
}
