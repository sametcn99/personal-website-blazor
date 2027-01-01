using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using personal_website_blazor.Services;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class MediaDetailsTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly Clock _clock = new();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private MediaDetailsCache Store(IMemoryCache memory, string? path = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Media:CachePath"] = path ?? _directory.FullName }).Build();
        return new MediaDetailsCache(memory, _clock, config, NullLogger<MediaDetailsCache>.Instance);
    }

    public void Dispose() => _directory.Delete(recursive: true);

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
        var service = new MediaDetailsService(api, Store(cache));
        var details = await service.LookupAsync(entry);
        Assert.Equal("98 min", details?.Duration);
        Assert.Equal([("IMDb", "https://www.imdb.com/title/tt1234567/"), ("Letterboxd", "https://boxd.it/2")],
            entry.SourceLinks().ToArray());
        Assert.Equal("Drama", details?.Genres);
        Assert.Equal("A. Director", entry.Director);
        Assert.Equal("3", entry.Rating);
        Assert.Same(details, await service.LookupAsync(entry));
        var watchlistItem = new ListEntry("Example", "2000", null, entry.ImdbId, null, null, null, null);
        Assert.Same(details, await service.LookupAsync("films", watchlistItem));
        Assert.Equal("/meta/movie/tt1234567.json", Assert.Single(api.Requests).AbsolutePath);
        using var restarted = new MemoryCache(new MemoryCacheOptions());
        var second = new MediaDetailsService(api, Store(restarted));
        Assert.Equal(details, await second.LookupAsync(entry));
        Assert.Null(await service.LookupAsync(entry with { ImdbId = null }));
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task RejectsWrongSeriesAndUncertainGames()
    {
        using var api = new Api(new { meta = new { imdb_id = "tt1234568" } },
            new { items = new[] { new { id = 1, name = "One" }, new { id = 2, name = "One" } } });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new MediaDetailsService(api, Store(cache));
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
        var service = new MediaDetailsService(api, Store(cache));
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
        var service = new MediaDetailsService(api, Store(cache));
        var result = await service.GameAsync($"Example ({year})", null);
        Assert.Equal(expected, result != null);
        Assert.Null(result?.Image);
        if (expected) Assert.Equal("Studio", result?.Credits);
    }

    private static readonly MediaDetails First = new(null, "98 min", "Drama", null, null);
    private static readonly MediaDetails Updated = First with { Duration = "100 min" };
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ColdMissesShareOneFetchWithoutBlockingOtherKeys()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var store = Store(memory);
        var release = new TaskCompletionSource<MediaDetails?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var visitors = Enumerable.Range(0, 50).Select(_ => store.GetAsync("movie/1", () =>
        {
            Interlocked.Increment(ref requests);
            return release.Task;
        })).ToArray();
        Assert.Equal(Updated, await store.GetAsync("series/1", () => Task.FromResult<MediaDetails?>(Updated)).WaitAsync(Timeout));
        release.SetResult(First);
        Assert.All(await Task.WhenAll(visitors).WaitAsync(Timeout), value => Assert.Same(First, value));
        Assert.Equal(1, requests);
        Assert.Equal(2, _directory.GetFiles().Length);
    }

    [Fact]
    public async Task WeekOldDiskHitReturnsImmediatelyAndRefreshesOnceForAllVisitors()
    {
        var key = "steam/../../Example/2020";
        using (var original = new MemoryCache(new MemoryCacheOptions()))
            await Store(original).GetAsync(key, () => Task.FromResult<MediaDetails?>(First));
        Assert.Single(_directory.GetFiles("*.json"));

        using var memory = new MemoryCache(new MemoryCacheOptions());
        var store = Store(memory);
        var requests = 0;
        var release = new TaskCompletionSource<MediaDetails?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<MediaDetails?> Fetch()
        {
            Interlocked.Increment(ref requests);
            started.TrySetResult();
            return release.Task;
        }

        _clock.Now += TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1);
        Assert.Equal(First, await store.GetAsync(key, Fetch).WaitAsync(Timeout));
        Assert.Equal(0, requests);
        _clock.Now += TimeSpan.FromSeconds(1);
        using var afterRestart = new MemoryCache(new MemoryCacheOptions());
        var stale = Store(afterRestart);
        var hits = Enumerable.Range(0, 50).Select(_ => stale.GetAsync(key, Fetch));
        Assert.All(await Task.WhenAll(hits).WaitAsync(Timeout), value => Assert.Equal(First, value));
        await started.Task.WaitAsync(Timeout);
        Assert.Equal(1, requests);
        release.SetResult(Updated);
        using var budget = new CancellationTokenSource(Timeout);
        while (await stale.GetAsync(key, Fetch) != Updated)
            await Task.Delay(10, budget.Token);

        using var again = new MemoryCache(new MemoryCacheOptions());
        Assert.Equal(Updated, await Store(again).GetAsync(key, Fetch));
        Assert.Equal(1, requests);
        Assert.Single(_directory.GetFiles());
    }

    [Fact]
    public async Task FailuresBackOffAndExpiredDataIsNotServedForever()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var store = Store(memory);
        const string key = "movie/2";
        var requests = 0;
        Task<MediaDetails?> Fail()
        {
            Interlocked.Increment(ref requests);
            throw new HttpRequestException("Unavailable");
        }

        Assert.Null(await store.GetAsync(key, Fail));
        _clock.Now += TimeSpan.FromMinutes(14);
        Assert.Null(await store.GetAsync(key, Fail));
        Assert.Equal(1, requests);
        _clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(First, await store.GetAsync(key, () => Task.FromResult<MediaDetails?>(First)));
        _clock.Now += TimeSpan.FromDays(30);
        Assert.Null(await store.GetAsync(key, Fail));
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task FailedRefreshKeepsLastGoodCopyWithoutExtendingItsAge()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var store = Store(memory);
        const string key = "movie/4";
        await store.GetAsync(key, () => Task.FromResult<MediaDetails?>(First));
        var file = Assert.Single(_directory.GetFiles()).FullName;
        var original = await File.ReadAllTextAsync(file);
        _clock.Now += TimeSpan.FromDays(10);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        Task<MediaDetails?> Fail()
        {
            Interlocked.Increment(ref requests);
            failed.TrySetResult();
            return Task.FromResult<MediaDetails?>(null);
        }

        Assert.Equal(First, await store.GetAsync(key, Fail));
        await failed.Task.WaitAsync(Timeout);
        Assert.Equal(First, await store.GetAsync(key, Fail));
        Assert.Equal(1, requests);
        Assert.Equal(original, await File.ReadAllTextAsync(file));

        using var restart = new MemoryCache(new MemoryCacheOptions());
        _clock.Now += TimeSpan.FromDays(20);
        Assert.Equal(Updated, await Store(restart).GetAsync(key, () => Task.FromResult<MediaDetails?>(Updated)));
    }

    [Fact]
    public async Task UnreadableOrUnwritableDiskDoesNotBreakLookups()
    {
        const string key = "series/3";
        using var first = new MemoryCache(new MemoryCacheOptions());
        await Store(first).GetAsync(key, () => Task.FromResult<MediaDetails?>(First));
        var path = Assert.Single(_directory.GetFiles()).FullName;
        await File.WriteAllTextAsync(path, "{bad data");
        using var second = new MemoryCache(new MemoryCacheOptions());
        Assert.Equal(Updated, await Store(second).GetAsync(key, () => Task.FromResult<MediaDetails?>(Updated)));

        using var third = new MemoryCache(new MemoryCacheOptions());
        var unwritable = Store(third, path);
        Assert.Same(First, await unwritable.GetAsync(key, () => Task.FromResult<MediaDetails?>(First)));
        Assert.Same(First, await unwritable.GetAsync(key, () => Task.FromResult<MediaDetails?>(Updated)));
    }
}
