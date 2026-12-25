using Bigarr.Api.Features.Playback;
using Bigarr.Domain.Metadata;
using static Bigarr.Api.Features.Playback.LinkSuggestions;

namespace Bigarr.Api.Tests.Playback;

/// <summary>
/// The ranking folds the library once and skips titles whose letters are too far apart: it must answer what comparing
/// every title with every other answers.
/// </summary>
public sealed class LinkSuggestionsEquivalenceTests
{
    private static readonly string[] Words =
    [
        "Distant", "Signal", "Écho", "pourpre", "The", "L’", "Les", "été", "Marée", "Straße", "Крейсер", "Тень", "七人の侍", "東京", "기생충", "ليلة", "İz", "2", "II", "&", "…", "a", "Zzz", "Å",
    ];

    [Fact]
    public void Ranks_like_comparing_every_title_in_full()
    {
        var random = new Random(7);
        string Title() => string.Join(' ', Enumerable.Range(0, random.Next(0, 5)).Select(_ => Words[random.Next(Words.Length)]));
        int? Year() => random.Next(5) == 0 ? null : random.Next(2000, 2004);
        string? Imdb() => random.Next(3) == 0 ? $"tt{random.Next(60)}" : null;

        // Few words, years and ids: many films share a title, a score or a TMDB id, some even their own id.
        var films = Enumerable.Range(0, 250)
            .Select(i => new Film(random.Next(20) == 0 ? i / 2 : i, random.Next(200), Imdb(), Title(), random.Next(2) == 0 ? Title() : null, Year(), Enumerable.Range(0, random.Next(4)).Select(_ => Title()).ToList()))
            .ToList();
        var library = new FoldedLibrary(films);

        string Edited(string title)
        {
            for (var edits = random.Next(6); edits > 0; edits--)
            {
                var at = random.Next(title.Length + 1);
                title = title[..at] + (random.Next(3) == 0 ? "" : "aeztш人"[random.Next(6)]) + title[Math.Min(title.Length, at + random.Next(2))..];
            }

            return title;
        }

        var close = 0;
        for (var i = 0; i < 1500; i++)
        {
            var film = films[random.Next(films.Count)];
            var item = new ItemFacts(Edited(film.Title), random.Next(3) == 0 ? Edited(film.OriginalTitle ?? Title()) : null, Year(), random.Next(4) == 0 ? random.Next(220) : null, Imdb()?.ToUpperInvariant());
            var hits = Enumerable.Range(0, random.Next(4)).Select(_ => new MovieMetadata { TmdbId = random.Next(220), Title = "Any", Year = Year() }).ToList();
            var expected = RankInFull(item, films, hits);
            Assert.Equal(expected.Select(Text), Rank(item, library, hits).Select(Text));
            close += expected.Count(s => s.Reasons.Contains(SuggestionReason.CloseTitle));
        }

        Assert.True(close > 500, $"only {close} close titles compared");
    }

    [Theory]
    [InlineData("abcd", "abcz", true)]
    [InlineData("abcd", "abyz", false)]
    [InlineData("abcdefgh", "abcdefyz", true)]
    [InlineData("abcdefgh", "abcdexyz", false)]
    [InlineData("abc", "abcz", true)]
    [InlineData("abc", "abz", false)]
    public void A_title_exactly_close_enough_is_kept(string mine, string title, bool close)
    {
        Assert.Equal(close, Similarity(mine, title) >= CloseEnough);
        Assert.Equal(close, Rank(new ItemFacts(mine, null, null, null, null), [new Film(1, 1, null, title, null, null, [])], []).Count == 1);
    }

    private static string Text(LinkSuggestion s) => $"{s.MovieId} {s.Title} ({s.Year}) {s.Score} {string.Join('+', s.Reasons)}";

    /// <summary>The ranking as it was first written: every title folded and compared for each item.</summary>
    private static List<LinkSuggestion> RankInFull(ItemFacts item, List<Film> films, List<MovieMetadata> hits)
    {
        var found = new Dictionary<int, (Film Film, Dictionary<SuggestionReason, int> Reasons)>();
        void Add(Film film, SuggestionReason reason, int score)
        {
            found.TryAdd(film.Id, (film, []));
            var reasons = found[film.Id].Reasons;
            reasons[reason] = Math.Max(score, reasons.GetValueOrDefault(reason));
        }

        int Bonus(int? year, int same, int near) => item.Year is null || year is null ? 0 : Math.Abs(item.Year.Value - year.Value) switch { 0 => same, 1 => near, _ => 0 };

        if (item.TmdbId is not null && films.FirstOrDefault(f => f.TmdbId == item.TmdbId) is { } sameTmdb)
        {
            Add(sameTmdb, SuggestionReason.SameTmdbId, 100);
        }

        foreach (var film in films.Where(f => item.ImdbId is not null && string.Equals(f.ImdbId, item.ImdbId, StringComparison.OrdinalIgnoreCase)))
        {
            Add(film, SuggestionReason.SameImdbId, 95);
        }

        foreach (var (i, hit) in hits.Index())
        {
            if (films.FirstOrDefault(f => f.TmdbId == hit.TmdbId) is { } film)
            {
                Add(film, SuggestionReason.TmdbSearch, 70 + Bonus(hit.Year ?? film.Year, 15, 8) + Math.Max(0, 5 - i));
            }
        }

        foreach (var film in films)
        {
            var best = film.AlternativeTitles.Append(film.Title).Append(film.OriginalTitle)
                .Max(title => Math.Max(Similarity(Fold(item.Title), Fold(title)), Similarity(Fold(item.OriginalTitle), Fold(title))));
            if (best >= 1)
            {
                var near = Bonus(film.Year, 90, 82);
                Add(film, near > 0 ? SuggestionReason.TitleAndYear : SuggestionReason.SameTitle, near > 0 ? near : item.Year is null || film.Year is null ? 60 : 45);
            }
            else if (best >= CloseEnough)
            {
                Add(film, SuggestionReason.CloseTitle, 20 + (int)Math.Round(30 * best) + Bonus(film.Year, 15, 8));
            }
        }

        return found.Values
            .Select(e => (e.Film, Reasons: e.Reasons.OrderByDescending(r => r.Value).ThenBy(r => r.Key).ToList()))
            .Select(e => new LinkSuggestion(e.Film.Id, e.Film.Title, e.Film.Year, null, 0, Math.Min(100, e.Reasons[0].Value + (5 * (e.Reasons.Count - 1))), e.Reasons.Select(r => r.Key).ToList()))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.MovieId)
            .Take(MaxSuggestions)
            .ToList();
    }
}
