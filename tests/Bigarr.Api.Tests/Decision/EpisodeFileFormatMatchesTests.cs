using Bigarr.Api.Features.Search;
using Bigarr.Decision.CustomFormats;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Quality;

namespace Bigarr.Api.Tests.Decision;

/// <summary>What the remembered formats of an episode file depend on besides the file itself. The inputs read from the database are in SeriesTargetsTests.</summary>
public sealed class EpisodeFileFormatMatchesTests
{
    private static readonly QualityDefinition Bluray = new() { Id = 7, Name = "Bluray-1080p", Source = QualitySource.Bluray, Resolution = 1080 };

    private readonly Clock _clock = new();
    private readonly EpisodeFileFormatMatches _matches;

    public EpisodeFileFormatMatchesTests() => _matches = new EpisodeFileFormatMatches(_clock);

    [Fact]
    public void An_answer_a_regex_ran_out_of_time_for_is_not_remembered()
    {
        var slow = Calculator("ReleaseGroupSpecification", "^(a+)+$");
        var file = File("Show.S01E01.1080p.BluRay.x264-GRP") with { ReleaseGroup = new string('a', 40) + "!" };

        Assert.Empty(_matches.Match(file, Bluray, slow, "formats"));

        Assert.Equal(1, slow.Timeouts);
        // The same key with formats that answer in time: the first, unfinished answer must not come back.
        Assert.Equal([1], _matches.Match(file, Bluray, Calculator("ReleaseGroupSpecification", "^a+"), "formats"));
    }

    [Fact]
    public void A_name_the_parser_cannot_read_is_read_again_the_next_day()
    {
        // The parser refuses an air date more than two weeks ahead, until it no longer is.
        var formats = Calculator("ReleaseTitleSpecification", "x264");
        var unread = File("Show.2999.12.24.1080p.WEB.x264-GRP");
        var read = File("Show.S01E01.1080p.WEB.x264-GRP") with { Id = 2 };
        var (first, other) = (_matches.Match(unread, Bluray, formats, "formats"), _matches.Match(read, Bluray, formats, "formats"));
        Assert.Same(first, _matches.Match(unread, Bluray, formats, "formats"));

        _clock.Now = _clock.Now.AddDays(1);

        Assert.NotSame(first, _matches.Match(unread, Bluray, formats, "formats"));
        Assert.Same(other, _matches.Match(read, Bluray, formats, "formats"));
    }

    [Fact]
    public void Languages_edited_in_place_and_a_corrected_quality_are_matched_again()
    {
        var formats = new CustomFormatCalculator([
            .. Calculator("LanguageSpecification", "2").Definitions,
            .. Calculator("ResolutionSpecification", "2160").Definitions.Select(d => d with { Id = 2 })]);
        var file = File("Show.S01E01.1080p.BluRay.x264-GRP");
        Assert.Empty(_matches.Match(file, Bluray, formats, "formats"));

        file.Languages.Add("French");
        Assert.Equal([1], _matches.Match(file, Bluray, formats, "formats"));

        Assert.Equal([1, 2], _matches.Match(file, new QualityDefinition { Id = 7, Name = Bluray.Name, Source = Bluray.Source, Resolution = 2160 }, formats, "formats"));
    }

    [Fact]
    public void A_pass_that_read_the_file_before_an_import_does_not_answer_for_the_pass_after()
    {
        // Two overlapping passes share the entry; the slower one writes the older file last.
        var formats = Calculator("ReleaseGroupSpecification", "^NEW$");
        var (before, after) = (File("Show.S01E01.1080p.BluRay.x264-OLD"), File("Show.S01E01.1080p.BluRay.x264-NEW"));

        Assert.Equal([1], _matches.Match(after, Bluray, formats, "formats"));
        Assert.Empty(_matches.Match(before, Bluray, formats, "formats"));
        Assert.Equal([1], _matches.Match(after, Bluray, formats, "formats"));
    }

    private static EpisodeFileRow File(string release) =>
        new(1, 7, release, release + ".mkv", 1_500_000_000, IndexerFlags.None, ["English"], release.Split('-')[^1], 2020, "en");

    private static CustomFormatCalculator Calculator(string implementation, string value) => new(CustomFormatJson.ParseMany(
        $$"""[ { "name": "f", "specifications": [ { "name": "s", "implementation": "{{implementation}}", "fields": { "value": {{(int.TryParse(value, out var number) ? $"{number}" : $"\"{value}\"")}} } } ] } ]""")
        .Select(d => d with { Id = 1 }));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
