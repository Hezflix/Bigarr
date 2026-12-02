using Bigarr.Api.Features.Import;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Parsing.Qualities;

namespace Bigarr.Api.Tests.Import;

/// <summary>Which languages an imported file keeps once its audio tracks are read.</summary>
public sealed class ImportLanguagesTests
{
    private static MediaInfo Tracks(params string[] languages) => new() { AudioLanguages = [.. languages] };

    [Fact]
    public void A_name_saying_multi_is_completed_by_the_tagged_tracks()
    {
        var languages = ImportService.WithAudioLanguages(["French"], Tracks("french", "English"), userChose: false, multi: true);

        Assert.Equal(["French", "English"], languages);
    }

    [Fact]
    public void A_name_saying_multi_and_no_language_takes_the_tracks()
    {
        Assert.Equal(["French", "English"], ImportService.WithAudioLanguages([], Tracks("French", "English"), userChose: false, multi: true));
    }

    [Fact]
    public void A_name_giving_no_language_takes_the_tracks()
    {
        Assert.Equal(["Japanese"], ImportService.WithAudioLanguages([], Tracks("Japanese"), userChose: false, multi: false));
    }

    [Fact]
    public void A_name_giving_its_languages_is_not_contradicted_by_the_tracks()
    {
        // A French dub tagged "eng" stays French.
        Assert.Equal(["French"], ImportService.WithAudioLanguages(["French"], Tracks("English"), userChose: false, multi: false));
    }

    [Fact]
    public void Languages_the_user_chose_at_grab_time_are_kept_as_they_are()
    {
        Assert.Equal(["French"], ImportService.WithAudioLanguages(["French"], Tracks("English"), userChose: true, multi: true));
    }

    [Fact]
    public void Untagged_or_unread_tracks_change_nothing()
    {
        Assert.Equal(["French"], ImportService.WithAudioLanguages(["French"], Tracks(), userChose: false, multi: true));
        Assert.Equal(["French"], ImportService.WithAudioLanguages(["French"], null, userChose: false, multi: true));
        Assert.Empty(ImportService.WithAudioLanguages([], null, userChose: false, multi: false));
    }

    [Theory]
    [InlineData("Movie.Title.2020.MULTi.1080p.BluRay.x264-GRP", true)]
    [InlineData("Movie.Title.2020.MULTI.VFF.2160p.WEB.H265-GRP.mkv", true)]
    [InlineData("Movie.Title.2020.FRENCH.1080p.BluRay.x264-GRP", false)]
    public void The_film_import_sees_multi_in_a_name(string name, bool multi)
    {
        Assert.Equal(multi, Bigarr.Parsing.Parser.HasMultipleLanguages(name));
    }

    [Fact]
    public void A_pack_file_says_multi_when_the_pack_does()
    {
        // The pack's files carry their own names, without the pack's MULTi.
        const string file = "Blue.Mountain.State.S01E01.1080p.WEBRip.x265-KFL.mkv";
        var pack = new Grab { ReleaseTitle = "Blue.Mountain.State.2010.S01.COMPLETE.MULTi.VFF.1080p.WEBRip.x265-KFL" };

        Assert.True(SeriesImportService.SaysMulti(Plan(Path.GetFileNameWithoutExtension(file), pack), file));
        Assert.False(SeriesImportService.SaysMulti(Plan(Path.GetFileNameWithoutExtension(file), null), file));
    }

    private static SeriesImportPlan Plan(string releaseTitle, Grab? grab) => new(
        "/downloads/" + releaseTitle + ".mkv",
        1,
        1,
        [1],
        releaseTitle,
        new QualityModel(Bigarr.Parsing.Qualities.Quality.WEBRip1080p),
        "KFL",
        ["French"],
        IndexerFlags.None,
        grab,
        Force: false,
        TransferMode.Move);

    [Theory]
    [InlineData("Show.S01E01.MULTi.1080p.WEB.H264-GRP", true)]
    [InlineData("Show.S01E01.MULTI.VFF.1080p.WEB.H265-GRP.mkv", true)]
    [InlineData("Show.S01E01.VOSTFR.1080p.WEB.H264-GRP", false)]
    public void The_series_import_sees_multi_in_a_name(string name, bool multi)
    {
        Assert.Equal(multi, Bigarr.Parsing.Episodes.Parser.HasMultipleLanguages(name));
    }
}
