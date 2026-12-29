using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using HtmlAgilityPack;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using personal_website_blazor.Services;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public sealed class ActivityTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Film = """
        | Watched | Title | Year | Synopsis | Rewatch | Diary rating | Current rating | Links |
        |---|---|---|---|---|---|---|---|
        | 2026-01-01 | A & B | [1990](https://example.org) | An example | Yes | 3 | 5 | [Diary](https://boxd.it/2) |
        | 2025-08-01 | A & B | 1990 | An example | — | — | 5 | [Diary](https://boxd.it/1) |
        """;
    private const string Series = """
        | Logged on | Series | Season | Season rating | Event ID |
        |---|---|---|---|---|
        | 2026-02-01 | [Example](https://www.imdb.com/title/tt123/) | Season 1 | 4.5 / 5 | serializd-1 |
        """;
    private const string Games = """
        | Date | Game | Activity | Rating | Public note | Event ID |
        |---|---|---|---|---|---|
        """;

    [Fact]
    public void RewatchesKeepTheirOriginalScoresAndStableIds()
    {
        var rows = DiaryParser.Parse("films", Film).ToArray();
        Assert.Equal("Rewatched", rows[0].Action);
        Assert.Equal("3", rows[0].Rating);
        Assert.Null(rows[1].Rating);
        Assert.NotEqual(rows[0].Id, rows[1].Id);
        Assert.Equal(rows[0].Id, DiaryParser.Parse("films", Film.Replace("A & B", "Corrected")).First().Id);
        Assert.Equal("A & B (1990)", rows[0].Title);
    }

    [Fact]
    public void EpisodesAndSeasonsHaveIndependentRatingsAndIds()
    {
        const string episodes = """
            | Logged on | Series | Season | Episode | Episode rating | Episode liked | Event ID |
            |---|---|---|---|---|---|---|
            | 2026-12-29 | [Example](https://www.imdb.com/title/tt1234567/) | S01 | E03 · Finale | — | — | serializd-3 |
            | 2026-12-29 | [Example](https://www.imdb.com/title/tt1234567/) | S01 | E02 · Test | 3 / 5 | — | serializd-2 |
            """;
        var rows = DiaryParser.Parse("series", episodes + "\n\n" + Series).ToArray();
        Assert.Equal(3, rows.Select(row => row.Id).Distinct().Count());
        Assert.Equal("Example · S01 E03 · Finale", rows[0].Title);
        Assert.Equal("tt1234567", rows[0].ImdbId);
        Assert.Equal([("IMDb", "https://www.imdb.com/title/tt1234567/"), ("Serializd", "https://serializd.com/review/3")],
            rows[0].SourceLinks().ToArray());
        Assert.Equal("https://serializd.com/review/2", rows[1].SourceLinks().Last().Href);
        Assert.Null(rows[0].Rating);
        Assert.Equal("3", rows[1].Rating);
        Assert.Equal("4.5", rows[2].Rating);
        Assert.Equal("Example · Season 1", rows[2].Title);
    }

    [Fact]
    public void EmptyGameDiaryIsValidAndOnlyPublicFieldsAreRead()
    {
        Assert.Empty(DiaryParser.Parse("games", Games));
        var row = Assert.Single(DiaryParser.Parse("games", Games +
            "\n| 2026-03-18 | [Sample](https://example.org/private) | Completed | 5/5 | Great | game-123 |\n\nPrivate"));
        Assert.Equal("Great", row.Description);
        Assert.Null(row.Url);
        Assert.Equal("Completed", row.Action);
        Assert.Throws<InvalidDataException>(() => DiaryParser.Parse("games", "Broken format").ToList());
    }

    [Fact]
    public void ManualEventsNeverTurnPrivateIdentifiersIntoLinks()
    {
        var manual = Series.Replace("serializd-1", "series-00000000-0000-0000-0000-000000000001");
        var entry = Assert.Single(DiaryParser.Parse("series", manual));
        Assert.Equal(("Serializd", "https://serializd.com/user/sametc001/diary"), entry.SourceLinks().Last());

        var film = Film.Replace("[Diary](https://boxd.it/2)",
            "film-00000000-0000-0000-0000-000000000001 · [Letterboxd](https://letterboxd.com/film/example/)");
        var row = DiaryParser.Parse("films", film).First();
        Assert.Equal(("Letterboxd", "https://letterboxd.com/film/example/"), Assert.Single(row.SourceLinks()));
    }

    [Theory]
    [InlineData("https://backloggd.com/games/example/", "https://backloggd.com/games/example/")]
    [InlineData("https://backloggd.com.example.org/games/example/", "https://backloggd.com/u/sametc001/journal/")]
    [InlineData("https://store.steampowered.com/app/42/", "https://backloggd.com/u/sametc001/journal/")]
    public void GameSourcesKeepOnlyIgdbAndBackloggd(string link, string expected)
    {
        var entry = Assert.Single(DiaryParser.Parse("games", $"""
            | Date | Game | Activity | Rating | Public note | Event ID | Links |
            |---|---|---|---|---|---|---|
            | 2026-01-01 | [Example](https://igdb.com/games/example/) | Started | — | — | game-1 | [Source]({link}) |
            """));
        Assert.Equal([("IGDB", "https://igdb.com/games/example/"), ("Backloggd", expected)],
            entry.SourceLinks().ToArray());
    }

    private sealed class PublicOutline : HttpMessageHandler
    {
        public int Calls;
        public HttpStatusCode? Failure;
        public bool IncludeLists;
        public string Life = "";
        public HttpStatusCode? LifeFailure;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("outline.sametcc.me", request.RequestUri!.Host);
            if (Failure.HasValue) return new HttpResponseMessage(Failure.Value);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            if (request.RequestUri.AbsolutePath == "/api/shares.info")
            {
                var source = ActivityService.Sources.Single(s => s.ShareId == body.GetProperty("id").GetString());
                var children = new[]
                {
                    new { title = source.Diary + " · 2026", id = source.Category },
                    new { title = "Private notes", id = "ignored" }
                }.ToList();
                if (IncludeLists && source.Category == "series")
                {
                    children.Add(new { title = "Archive Overview", id = "shows" });
                    children.Add(new { title = "Personal Lists", id = "picks" });
                }
                if (IncludeLists && source.Category == "games")
                    children.Add(new { title = "Play Status", id = "status" });
                return Reply(new { sharedTree = new { children } });
            }
            Assert.Equal("/api/documents.info", request.RequestUri.AbsolutePath);
            if (body.GetProperty("shareId").GetString() == ActivityService.LifeShare)
            {
                Assert.False(body.TryGetProperty("id", out _));
                if (LifeFailure is { } status) return new HttpResponseMessage(status);
                return Reply(new { document = new { text = Life } });
            }
            var text = body.TryGetProperty("id", out var id) ? id.GetString() switch
            {
                "films" => Film,
                "series" => Series,
                "games" => Games,
                "shows" => """
                    ## Currently watching

                    | Series | Latest diary entry |
                    |---|---|
                    | [Current TV (2024)](https://www.imdb.com/title/tt1234567/) | S02 E04 |
                    """,
                "picks" => """
                    ## New picks

                    | Rank | Series | Premiere |
                    |---|---|---|
                    | 1 | [Future TV](https://www.imdb.com/title/tt1234568/) | 2027 |
                    """,
                "status" => """
                    ## Playing

                    | Game | Status |
                    |---|---|
                    | [Active game (2020)](https://www.igdb.com/games/active-game/) | — |
                    | [Second game (2021)](https://www.igdb.com/games/second-game/) | — |

                    ### Wishlist

                    | Game | Year |
                    |---|---|
                    | [Upcoming game](https://www.igdb.com/games/upcoming-game/) | 2027 |
                    """,
                _ => throw new InvalidOperationException()
            } : "My current projects <script>alert(1)</script>";
            if (IncludeLists && !body.TryGetProperty("id", out _))
                text += """

                    ## Currently watching

                    [My watch progress on Serializd](https://serializd.com/user/sametc001/currently_watching)

                    ## What I’m playing

                    [My playing list on Backloggd](https://backloggd.com/u/sametc001/games/playing/)

                    Still playing on weekends.

                    [External](https://letterboxd.com/film/example/) · [Home](https://sametcc.me/) · [Local](/blog) · [Section](#current)
                    """;
            return Reply(new { document = new { text } });
        }

        private static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK)
            { Content = JsonContent.Create(new { data }) };
    }

    private WebApplicationFactory<Program> Site(string path, PublicOutline handler) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Activity:CachePath"] = path }));
            builder.ConfigureServices(services =>
                services.AddHttpClient("OutlinePublic").ConfigurePrimaryHttpMessageHandler(() => handler));
        });

    [Theory]
    [InlineData("/activity", "https://serializd.com/user/sametc001/")]
    [InlineData("/activity?category=life", "https://serializd.com/user/sametc001/")]
    [InlineData("/activity?view=watchlists", "https://www.igdb.com/games/upcoming-game/")]
    [InlineData("/activity?view=lists", "https://www.imdb.com/title/tt1234568/")]
    [InlineData("/now", "https://letterboxd.com/film/example/")]
    public async Task OnlyExternalActivityLinksOpenInNewTabs(string route, string expected)
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            await using var app = Site(path.FullName, new PublicOutline { IncludeLists = true });
            using var client = app.CreateClient();
            var doc = new HtmlDocument();
            doc.LoadHtml(await client.GetStringAsync(route));
            var links = doc.DocumentNode.SelectNodes("//div[contains(@class,'diary') or contains(@class,'now-content')]//a[@href]");
            Assert.Contains(links, link => link.Attributes["href"].Value == expected);
            if (route == "/now")
                Assert.Contains(links, link => link.Attributes["href"].Value == "https://sametcc.me/");
            else
                Assert.NotNull(doc.DocumentNode.SelectSingleNode("//header[@class='intro']//a[@href='/rss']"));
            foreach (var link in links)
            {
                var href = link.Attributes["href"].Value;
                if (href.StartsWith("https://") && !href.StartsWith("https://sametcc.me/"))
                {
                    Assert.Equal("_blank", link.GetAttributeValue("target", ""));
                    Assert.Equal("noopener noreferrer", link.GetAttributeValue("rel", ""));
                }
                else Assert.Null(link.Attributes["target"]);
            }
        }
        finally { path.Delete(true); }
    }

    [Fact]
    public async Task ListsAndCurrentTitlesAreDiscoveredWithoutAddingDiaryEvents()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new PublicOutline { IncludeLists = true };
            await using (var app = Site(path.FullName, handler))
            {
                using var client = app.CreateClient();
                var lists = await client.GetStringAsync("/activity?view=lists");
                Assert.Contains("New picks", lists);
                Assert.Contains("Future TV", lists);
                var queue = await client.GetStringAsync("/activity?view=watchlists");
                Assert.Contains("Upcoming game", queue);
                Assert.Contains("https://www.igdb.com/games/upcoming-game/", queue);
                foreach (var route in new[] { "/activity", "/now" })
                {
                    var body = await client.GetStringAsync(route);
                    Assert.Contains("Active game", body);
                    Assert.Contains("Second game", body);
                    Assert.Contains("Current TV", body);
                    Assert.Equal(2, body.Split("https://serializd.com/user/sametc001/currently_watching").Length);
                    Assert.Equal(2, body.Split("https://backloggd.com/u/sametc001/games/playing/").Length);
                    Assert.Contains("Still playing on weekends.", body);
                    Assert.Contains("https://www.imdb.com/title/tt1234567/", body);
                    Assert.Contains("https://www.igdb.com/games/active-game/", body);
                    Assert.DoesNotContain("stremio.com", body);
                    Assert.DoesNotContain("Cinemeta", body);
                    Assert.DoesNotContain("store.steampowered.com", body);
                    Assert.Contains("My current projects", body);
                    Assert.DoesNotContain("Upcoming game", body);
                }
                var rss = await client.GetStringAsync("/rss/activity.xml");
                Assert.Equal(3, XDocument.Parse(rss).Descendants("item").Count());
                Assert.DoesNotContain("Future TV", rss);
            }
            await using var revoked = Site(path.FullName, new PublicOutline { Failure = HttpStatusCode.Forbidden });
            using var reader = revoked.CreateClient();
            Assert.DoesNotContain("Future TV", await reader.GetStringAsync("/activity?view=lists"));
            Assert.Empty(path.GetFiles("*-lists.json"));
        }
        finally { path.Delete(true); }
    }

    [Fact]
    public async Task TimelineAndFeedsShareOneSnapshotAndSurviveOfflineRestart()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new PublicOutline();
            await using (var app = Site(path.FullName, handler))
            {
                using var client = app.CreateClient();
                var timeline = await client.GetStringAsync("/activity");
                Assert.Contains("A &amp; B", timeline);
                Assert.Contains("https://letterboxd.com/sametc001", timeline);
                Assert.Contains("https://serializd.com/user/sametc001/", timeline);
                Assert.Contains("https://backloggd.com/u/sametc001/", timeline);
                Assert.Contains("Outline API", timeline);
                Assert.Contains("My current projects", timeline);
                Assert.Contains("header-activity-click", timeline);
                Assert.DoesNotContain("alert(1)", timeline);
                var now = await client.GetStringAsync("/now");
                Assert.Contains("My current projects", now);
                Assert.DoesNotContain("alert(1)", now);
                var feed = await client.GetStringAsync("/rss/activity.xml");
                var items = XDocument.Parse(feed).Descendants("item").ToArray();
                Assert.Equal(3, items.Length);
                Assert.Contains("Season 1", items[0].Element("title")!.Value);
                Assert.Equal(3, items.Select(i => i.Element("guid")!.Value).Distinct().Count());
                Assert.DoesNotContain("serializd-1", feed);
                Assert.Empty(XDocument.Parse(await client.GetStringAsync("/rss/games.xml")).Descendants("item"));
                Assert.Equal(8, handler.Calls);
                Assert.Equal(5, path.GetFiles("*.json").Length);
            }

            await using var offline = Site(path.FullName, new PublicOutline { Failure = HttpStatusCode.ServiceUnavailable });
            using var reader = offline.CreateClient();
            Assert.Contains("Rewatched", await reader.GetStringAsync("/rss/films.xml"));

            await using var revoked = Site(path.FullName, new PublicOutline { Failure = HttpStatusCode.NotFound });
            using var unavailable = revoked.CreateClient();
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await unavailable.GetAsync("/rss/films.xml")).StatusCode);
            Assert.Empty(path.GetFiles("*.json"));
        }
        finally { path.Delete(true); }
    }

    [Fact]
    public void LifeNotesUseLocalDatesAndKeepStableLinksWhenEdited()
    {
        const string notes = """
            Untagged introduction.

            ## 2026-12-28

            A & B

            A second paragraph.

            29.12.2026 08:15
            Morning walk

            ## 2026-12-29 20:00

            Evening walk

            ## 2026-02-30

            Invalid date

            ## 2026-12-30
            """;
        var entries = LifeUpdateParser.Parse(notes);
        Assert.Equal(["Evening walk", "Morning walk", "A & B"], entries.Select(e => e.Title).ToArray());
        Assert.Equal("A second paragraph.", entries.Last().Description);
        Assert.Equal(new TimeOnly(8, 15), entries[1].LocalTime);
        Assert.Equal("life-202612292000", entries[0].Id);
        Assert.Equal("life-20261228", entries.Last().Id);
        Assert.Equal(entries.First().Id, LifeUpdateParser.Parse(notes.Replace("Evening walk", "A night out")).First().Id);
        Assert.Empty(LifeUpdateParser.Parse("\n\n"));
        Assert.Empty(LifeUpdateParser.Parse("## 2026-12-29 25:30\n\nInvalid time"));
        Assert.Empty(LifeUpdateParser.Parse("Not a dated note."));
        var hardBreak = Assert.Single(LifeUpdateParser.Parse("29.12.2026<br>İlk not"));
        Assert.Equal("İlk not", hardBreak.Title);
    }

    [Fact]
    public async Task LifeAppearsInTheTimelineAndBothFeedsWithoutMediaLookups()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new PublicOutline { Life = """
                ## 2026-12-29 09:30

                First day & a new beginning.

                A longer note with **emphasis** and [a label](https://example.com/unlisted).

                <script>alert(42)</script>

                ## 2026-12-28
                A second update.
                """ };
            await using var app = Site(path.FullName, handler);
            using var client = app.CreateClient();
            var page = await client.GetStringAsync("/activity?category=life");
            Assert.Contains("First day &amp; a new beginning.", page);
            Assert.Contains("A longer note with emphasis and a label.", page);
            Assert.Contains("09:30", page);
            Assert.DoesNotContain("alert(42)", page);
            Assert.DoesNotContain("example.com/unlisted", page);
            Assert.DoesNotContain("Season 1", page);
            Assert.Contains("/rss/life.xml", page);
            Assert.Contains("First day &amp; a new beginning.", await client.GetStringAsync("/activity"));
            Assert.Contains("/rss/life.xml", await client.GetStringAsync("/rss"));

            var life = XDocument.Parse(await client.GetStringAsync("/rss/life.xml")).Descendants("item").ToArray();
            Assert.Equal(2, life.Length);
            Assert.Equal("First day & a new beginning.", life[0].Element("title")!.Value);
            Assert.Contains("A longer note", life[0].Element("description")!.Value);
            var link = new Uri(life[0].Element("link")!.Value);
            Assert.Equal("?category=life", link.Query);
            Assert.Contains($"id=\"{link.Fragment[1..]}\"", page);
            var combined = XDocument.Parse(await client.GetStringAsync("/rss/activity.xml")).Descendants("item").ToArray();
            Assert.Equal(5, combined.Length);
            Assert.Equal(life[0].Element("guid")!.Value, combined[0].Element("guid")!.Value);
            Assert.DoesNotContain("First day", await client.GetStringAsync("/rss/films.xml"));
        }
        finally { path.Delete(true); }
    }

    [Fact]
    public async Task ClearingOrUnsharingLifeRemovesOldNotesWithoutBreakingTheDiaries()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var handler in new[] {
                new PublicOutline { Life = "2026-12-29 — Test note" },
                new PublicOutline(),
                new PublicOutline { Life = "2026-12-29 — Test note" },
                new PublicOutline { LifeFailure = HttpStatusCode.Forbidden }
            })
            {
                await using var app = Site(path.FullName, handler);
                using var client = app.CreateClient();
                var body = await client.GetStringAsync("/activity?category=life");
                Assert.Equal(handler.Life.Length > 0, body.Contains("Test note"));
                var feed = await client.GetAsync("/rss/life.xml");
                if (handler.LifeFailure != null)
                {
                    Assert.Equal(HttpStatusCode.ServiceUnavailable, feed.StatusCode);
                    Assert.False(File.Exists(Path.Combine(path.FullName, ActivityService.LifeShare + ".json")));
                }
                else if (handler.Life.Length == 0)
                {
                    Assert.Empty(XDocument.Parse(await feed.Content.ReadAsStringAsync()).Descendants("item"));
                    Assert.Contains("No life updates yet.", body);
                }
                Assert.Contains("Season 1", await client.GetStringAsync("/rss/activity.xml"));
            }
        }
        finally { path.Delete(true); }
    }
}
