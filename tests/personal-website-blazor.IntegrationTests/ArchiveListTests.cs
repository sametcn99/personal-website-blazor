using personal_website_blazor.Services;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class ArchiveListTests
{
    [Fact]
    public void SplitWatchlistsCombineNewestFirstAndRetainTitlesWithoutImdb()
    {
        const string one = """
            ## A

            | Title | Year | Added | Links |
            |---|---|---|---|
            | A & B | [2021](https://outline.example/private) | 2026-10-05 | [IMDb](https://www.imdb.com/title/tt1234567/) |
            """;
        const string two = """
            | Title | Year | Added | Links |
            |---|---|---|---|
            | Z | 2022 | 2026-12-20 | [Letterboxd](https://boxd.it/a1) |
            | Unlinked | 2023 | — | [IMDb](https://example.org/title/tt1234567/) |
            """;
        var a = ArchiveListParser.Parse("films", "Watchlist · A", one);
        var b = ArchiveListParser.Parse("films", "Watchlist · U–Z", two);
        var combined = Assert.Single(ArchiveListParser.Combine(a.Concat(b).Concat(a)));
        Assert.Equal(3, combined.Items.Length);
        Assert.Equal("https://boxd.it/a1", combined.Items[0].Url);
        Assert.Equal("A & B", combined.Items[1].Title);
        Assert.Equal("tt1234567", combined.Items[1].ImdbId);
        Assert.Null(combined.Items[2].Url);
        Assert.Empty(ArchiveListParser.Parse("films", "Notes", one));
    }

    [Theory]
    [InlineData("series", "Series", "Premiere", "https://www.imdb.com/title/tt11280740/")]
    [InlineData("games", "Game", "Year", "https://www.igdb.com/games/hades--1/")]
    public void FuturePersonalListsPreservePositionsAndIndependentMembership(string category,
        string column, string year, string url)
    {
        var template = $"""
            | Rank | {column} | {year} | Rating |
            |---|---|---|---|
            """;
        Assert.Empty(ArchiveListParser.Parse(category, "Personal Lists", template));
        var md = $"""
            ## Picks

            [Open list](https://example.org/private)

            {template}
            | 2 | Second | 2025 | — |
            | 1 | [First]({url}) | 2020 | 4 / 5 |

            ## Another list

            {template}
            | 1 | [First]({url}) | 2020 | 4 / 5 |
            """;
        var lists = ArchiveListParser.Combine(ArchiveListParser.Parse(category, "Personal Lists", md));
        Assert.Equal(2, lists.Length);
        Assert.Null(lists[0].Url);
        Assert.Equal("First", lists[0].Items[0].Title);
        Assert.Equal(url, lists[0].Items[0].Url);
        Assert.Equal("4", lists[0].Items[0].Rating);
        Assert.Equal(url, Assert.Single(lists[1].Items).Url);
    }

    [Fact]
    public void PlayingAllowsMultipleGamesWithoutImportingCompletedOrAbandoned()
    {
        const string status = """
            ## Playing

            | Game | Status |
            |---|---|
            | [Hades (2020)](https://www.igdb.com/games/hades--1/) | Also completed |
            | [Portal (2007)](https://www.igdb.com/games/portal/) | — |

            ## Completed

            | Game | Year |
            |---|---|
            | Other | 2000 |

            ## Backlog and wishlist

            ### Backlog

            | Game | Year |
            |---|---|

            ### Wishlist

            | Game | Year |
            |---|---|
            | [Example](https://www.igdb.com/games/example/) | 2027 |
            """;
        var lists = ArchiveListParser.Parse("games", "Play Status", status).ToArray();
        Assert.Equal(3, lists.Length);
        Assert.Equal(2, lists[0].Items.Length);
        Assert.Equal("Hades", lists[0].Items[0].Title);
        Assert.Equal("2020", lists[0].Items[0].Year);
        Assert.Empty(lists[1].Items);
        Assert.Equal("Example", Assert.Single(lists[2].Items).Title);
    }

    [Fact]
    public void PublicMetadataSupportsCombinedSearchAndExactGenreMatchingAcrossLists()
    {
        var film = Assert.Single(ArchiveListParser.Parse("films", "Watchlist · A", """
            | Title | Year | Synopsis | Director | Genre | Country | Min | Cast | Added | Links |
            |---|---|---|---|---|---|---|---|---|---|
            | Sample | 2002 | A & B | [Ümit Ünal](https://outline.example/director) | Drama, Mystery | Turkey | 91 | Ali Poyrazoğlu | 2026-12-26 | — |
            """));
        var tv = Assert.Single(ArchiveListParser.Parse("series", "Watchlist", """
            | Series | Premiere | Origin | Genres |
            |---|---|---|---|
            | Show | 2021 | US | Drama · Action & Adventure |
            """));
        var game = Assert.Single(ArchiveListParser.Parse("games", "Play Status", """
            ### Wishlist

            | Game | Year | Studio | Genres |
            |---|---|---|---|
            | Game | 2021 | Studio | Action, Strategy |
            """));
        var items = new[] { film, tv, game }.Select(l => new LibraryItem(l, Assert.Single(l.Items))).ToArray();
        LibraryItem[] Search(string query, string? year = null, string? genre = null) =>
            ArchiveListQuery.Apply(items, query, year, genre, ListOrder.Default);

        var movie = Assert.Single(Search(" umit unal ", "2002", "Mystery")).Entry;
        Assert.Equal("A & B", movie.Synopsis);
        Assert.Equal("Ümit Ünal", movie.Director);
        Assert.Equal(91, movie.Minutes);
        Assert.Equal("Turkey", movie.Country);
        Assert.Equal(movie, Assert.Single(Search("poyrazoglu")).Entry);
        Assert.Null(movie.Url);
        Assert.Empty(Search("Sample", "2021"));
        Assert.Equal("US", Assert.Single(Search("", "2021", "Drama")).Entry.Country);
        Assert.Equal(game, Assert.Single(Search("", genre: "Action")).List);
        Assert.Equal(game, Assert.Single(Search("studio", "2021", "Strategy")).List);
        Assert.Equal(2, Search("", genre: "Drama").Length);
    }

    [Theory]
    [InlineData(ListOrder.Default, "CAB")]
    [InlineData(ListOrder.TitleAsc, "ABC")]
    [InlineData(ListOrder.TitleDesc, "CBA")]
    [InlineData(ListOrder.Newest, "BAC")]
    [InlineData(ListOrder.Oldest, "ABC")]
    [InlineData(ListOrder.Shortest, "BAC")]
    [InlineData(ListOrder.Longest, "ABC")]
    [InlineData(ListOrder.Recent, "ABC")]
    [InlineData(ListOrder.Earliest, "BAC")]
    public void SortingKeepsUnknownValuesLastAndDoesNotChangeTheArchive(ListOrder order, string expected)
    {
        var list = Assert.Single(ArchiveListParser.Parse("films", "Watchlist · A", """
            | Title | Year | Min | Added |
            |---|---|---|---|
            | C | — | — | — |
            | A | 2002 | 101 | 2026-09-01 |
            | B | 2013 | 89 | 2025-09-01 |
            """));
        var items = list.Items.Select(entry => new LibraryItem(list, entry)).ToArray();
        var results = ArchiveListQuery.Apply(items, "", null, null, order);
        Assert.Equal(expected, string.Concat(results.Select(i => i.Entry.Title)));
        Assert.Equal("CAB", string.Concat(items.Select(i => i.Entry.Title)));
    }
}
