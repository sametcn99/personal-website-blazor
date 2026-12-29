using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using personal_website_blazor.Services;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class MediaDetailsTests
{
    private sealed class Api(params object[] responses) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Uri> Requests { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Null(request.Headers.Authorization);
            Requests.Add(request.RequestUri!);
            return Task.FromResult(responses.Length < Requests.Count
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(responses[Requests.Count - 1]) });
        }
    }

    [Fact]
    public async Task ExactImdbMatchIsCachedWithoutChangingTheDiaryScore()
    {
        const string source = """
            | Watched | Title | Year | Synopsis | Director | Rewatch | Diary rating | Links |
            |---|---|---|---|---|---|---|---|
            | 2026-01-02 | Example | 2000 | Sample | A. Director | — | 3 | [IMDb](https://www.imdb.com/title/tt1234567/) · [Diary](https://boxd.it/2) |
            """;
        var entry = Assert.Single(DiaryParser.Parse("films", source));
        using var api = new Api(new { meta = new { imdb_id = "tt1234567", runtime = "98 min", genres = new[] { "Drama" } } });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new MediaDetailsService(api, cache, NullLogger<MediaDetailsService>.Instance);
        var details = await service.LookupAsync(entry);
        Assert.Equal("98 min", details?.Duration);
        Assert.Equal([("IMDb", "https://www.imdb.com/title/tt1234567/"), ("Letterboxd", "https://boxd.it/2")],
            entry.SourceLinks().ToArray());
        Assert.Equal("Drama", details?.Genres);
        Assert.Equal("A. Director", entry.Director);
        Assert.Equal("3", entry.Rating);
        Assert.Same(details, await service.LookupAsync(entry));
        Assert.Equal("/meta/movie/tt1234567.json", Assert.Single(api.Requests).AbsolutePath);
        Assert.Null(await service.LookupAsync(entry with { ImdbId = null }));
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task RejectsWrongSeriesAndUncertainGames()
    {
        using var api = new Api(new { meta = new { imdb_id = "tt1234568" } },
            new { items = new[] { new { id = 1, name = "One" }, new { id = 2, name = "One" } } });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new MediaDetailsService(api, cache, NullLogger<MediaDetailsService>.Instance);
        var entry = new DiaryEntry("sample", new DateOnly(2026, 1, 1), "series", "Watched",
            "Example", null, null, "", "tt1234567");
        Assert.Null(await service.LookupAsync(entry));
        Assert.Equal("/meta/series/tt1234567.json", api.Requests[0].AbsolutePath);
        Assert.Null(await service.GameAsync("One (2020)", null));
        Assert.Equal(2, api.Requests.Count);
        Assert.Null(await service.GameAsync("Unknown (2020)", null));
    }

    [Theory]
    [InlineData("https://www.igdb.com/games/hades--1/")]
    [InlineData("https://igdb.com/games/hades--1")]
    public async Task GameKeepsItsIgdbLinkWhenLoadingArtwork(string url)
    {
        var entry = Assert.Single(DiaryParser.Parse("games", $"""
            | Date | Game | Activity | Rating | Public note | Event ID |
            |---|---|---|---|---|---|
            | 2026-01-02 | [Hades]({url}) | Started | — | — | game-1 |
            """));
        const string image = "https://shared.steamstatic.com/header.jpg";
        var game = new { name = "Hades", release_date = new { date = "Sep 17, 2020" }, header_image = image };
        using var api = new Api(new Dictionary<string, object> { ["1145360"] = new { data = game } });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new MediaDetailsService(api, cache, NullLogger<MediaDetailsService>.Instance);
        Assert.Equal(image, (await service.LookupAsync(entry))?.Image);
        Assert.Equal(url, entry.Url);
        Assert.Equal([("IGDB", url), ("Backloggd", "https://backloggd.com/u/sametc001/journal/")],
            entry.SourceLinks().ToArray());
        Assert.Equal("/api/appdetails", Assert.Single(api.Requests).AbsolutePath);
    }

    [Theory]
    [InlineData("1988", false)]
    [InlineData("2020", true)]
    public async Task SteamRequiresMatchingNameAndReleaseYear(string year, bool expected)
    {
        var game = new { name = "Example", release_date = new { date = "Sep 17, 2020" },
            header_image = "https://example.org/other-image.jpg", developers = new[] { "Studio" } };
        using var api = new Api(new { items = new[] { new { name = "Example", id = 42 } } },
            new Dictionary<string, object> { ["42"] = new { data = game } });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new MediaDetailsService(api, cache, NullLogger<MediaDetailsService>.Instance);
        var result = await service.GameAsync($"Example ({year})", null);
        Assert.Equal(expected, result != null);
        Assert.Null(result?.Image);
        if (expected) Assert.Equal("Studio", result?.Credits);
    }
}
