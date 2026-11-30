using System.Globalization;
using System.Text.RegularExpressions;
using Bigarr.Parsing.Episodes.Model;
using EpisodeParser = Bigarr.Parsing.Episodes.Parser;

namespace Bigarr.Api.Infrastructure.Tv;

/// <summary>
/// Sonarr's episode parser, plus the one correction Bigarr makes to its result: a half episode ("E21.5", "S01E21.5").
/// Sonarr's mini-series pattern ("Part01", "E01") and its season/episode patterns stop at the whole number, so
/// "Show E21.5" reads as S01E21 and takes the episode's place. The vendored parser is not edited (VENDORED.md):
/// the result is corrected here into the special number the parser itself gives "Show - 21.5", which
/// <see cref="EpisodeMapper"/> maps to the special that airs after episode 21.
/// </summary>
public static partial class SeriesNameParser
{
    /// <exception cref="Exception">Whatever the vendored parser throws.</exception>
    public static ParsedEpisodeInfo? ParseTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return CorrectHalfEpisode(EpisodeParser.ParseTitle(title), title, fromTitle: null);
    }

    /// <exception cref="Exception">Whatever the vendored parser throws.</exception>
    public static ParsedEpisodeInfo? ParsePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fileName = Path.GetFileName(path);
        var parsed = EpisodeParser.ParsePath(path);

        // The parser joins a file name without a season to its "Season N" folder: whether the season came from
        // the name itself is read on the name alone.
        return CorrectHalfEpisode(parsed, fileName, fromTitle: parsed is { IsMiniSeries: false } ? () => EpisodeParser.ParseTitle(fileName) : null);
    }

    private static ParsedEpisodeInfo? CorrectHalfEpisode(ParsedEpisodeInfo? parsed, string name, Func<ParsedEpisodeInfo?>? fromTitle)
    {
        if (parsed is null || parsed.FullSeason || parsed.Special || parsed.IsDaily || parsed.AbsoluteEpisodeNumbers.Length > 0
            || parsed.SpecialAbsoluteEpisodeNumbers.Length > 0 || parsed.EpisodeNumbers.Length != 1 || parsed.SeasonNumbers.Count != 1)
        {
            return parsed;
        }

        var episode = parsed.EpisodeNumbers[0];
        var season = parsed.SeasonNumbers[0];
        var half = HalfEpisodeRegex.Matches(name).FirstOrDefault(m =>
            int.Parse(m.Groups["whole"].Value, CultureInfo.InvariantCulture) == episode
            && (!m.Groups["season"].Success || int.Parse(m.Groups["season"].Value, CultureInfo.InvariantCulture) == season));
        if (half is null)
        {
            return parsed;
        }

        // A season the name does not carry was guessed (mini-series: season 1) or taken from the folder: the number
        // counts over the whole show, as an absolute number, as anime packs number it. A season in the name holds it.
        var seasonGuessed = !half.Groups["season"].Success
            && (parsed.IsMiniSeries || (fromTitle?.Invoke() is { IsMiniSeries: true }));
        parsed.SeasonNumbers = [seasonGuessed ? 0 : season];
        parsed.EpisodeNumbers = [];
        parsed.SpecialAbsoluteEpisodeNumbers = [decimal.Parse($"{episode}.{half.Groups["fraction"].Value}", CultureInfo.InvariantCulture)];
        parsed.Special = true;
        parsed.IsMiniSeries = false;
        return parsed;
    }

    /// <summary>"E21.5", "Ep 21.5", "S01E21.5.1080p", "1x21.5"; not "E05.5.1" (audio channels after the episode).</summary>
    [GeneratedRegex(@"(?<![a-z\d])(?:(?:s(?<season>\d{1,4})[ ._-]?)?ep?|(?<season>\d{1,4})x)[ ._]?(?<whole>\d{1,4})\.(?<fraction>\d{1,2})(?!\d|\.\d(?!\d))", RegexOptions.IgnoreCase)]
    private static partial Regex HalfEpisodeRegex { get; }
}
