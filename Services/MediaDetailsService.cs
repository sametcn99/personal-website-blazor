using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace personal_website_blazor.Services;

public sealed record MediaDetails(string? Image, string? Duration, string? Genres, string? Credits,
    string? Summary);

public sealed class MediaDetailsService(IHttpClientFactory clients, IMemoryCache cache,
    ILogger<MediaDetailsService> logger)
{
    private static readonly Regex Imdb = new(@"^tt[0-9]{7,10}$");

    public static string? Poster(DiaryEntry entry) => PosterFor(entry.ImdbId);

    public static string? PosterFor(string? id) =>
        id != null && Imdb.IsMatch(id)
            ? $"https://images.metahub.space/poster/small/{id}/img" : null;

    public Task<MediaDetails?> LookupAsync(DiaryEntry entry)
    {
        if (entry.Category == "games") return GameAsync(entry.Title, entry.Url);
        if (entry.ImdbId is not { } id || !Imdb.IsMatch(id)) return Task.FromResult<MediaDetails?>(null);
        var type = entry.Category == "series" ? "series" : "movie";
        return CachedAsync($"{type}/{id}", async client =>
        {
            var json = await ReadAsync(client, $"https://v3-cinemeta.strem.io/meta/{type}/{id}.json");
            var meta = json.GetProperty("meta");
            if (Text(meta, "imdb_id") != id) return null;
            return new MediaDetails(Poster(entry), Text(meta, "runtime"), Join(meta, "genres"),
                Join(meta, "cast"), Text(meta, "description"));
        });
    }

    public Task<MediaDetails?> GameAsync(string title, string? igdbUrl)
    {
        // The current Now document uses the IGDB release link without a year.
        var knownHades = igdbUrl?.TrimEnd('/') is "https://www.igdb.com/games/hades--1" or "https://igdb.com/games/hades--1";
        var match = Regex.Match(title, @"^(.+?) \(([0-9]{4})\)$");
        if (!match.Success && !knownHades) return Task.FromResult<MediaDetails?>(null);
        var name = knownHades ? "Hades" : match.Groups[1].Value;
        var year = knownHades ? "2020" : match.Groups[2].Value;
        return CachedAsync($"steam/{name}/{year}", async client =>
        {
            const string store = "https://store.steampowered.com";
            int appId;
            if (knownHades) appId = 1145360;
            else
            {
                var result = await ReadAsync(client,
                    $"{store}/api/storesearch/?term={Uri.EscapeDataString(name)}&l=english&cc=us");
                var exact = result.GetProperty("items").EnumerateArray()
                    .Where(item => string.Equals(Text(item, "name"), name, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (exact.Length != 1 || !exact[0].GetProperty("id").TryGetInt32(out appId)) return null;
            }

            var data = await ReadAsync(client, $"{store}/api/appdetails?appids={appId}&l=english&cc=us");
            var game = data.GetProperty(appId.ToString()).GetProperty("data");
            if (!string.Equals(Text(game, "name"), name, StringComparison.OrdinalIgnoreCase) ||
                Text(game.GetProperty("release_date"), "date")?.EndsWith(year, StringComparison.Ordinal) != true)
                return null;
            var image = Uri.TryCreate(Text(game, "header_image"), UriKind.Absolute, out var uri)
                && uri.Scheme == "https" && uri.Host.EndsWith(".steamstatic.com", StringComparison.Ordinal)
                ? uri.AbsoluteUri : null;
            return new MediaDetails(image, null, Join(game, "genres", "description"), Join(game, "developers"), null);
        });
    }

    private Task<MediaDetails?> CachedAsync(string key, Func<HttpClient, Task<MediaDetails?>> fetch) =>
        cache.GetOrCreateAsync("activity-media/" + key, async item =>
        {
            item.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15);
            try
            {
                using var client = clients.CreateClient("PublicMedia");
                var result = await fetch(client);
                if (result != null) item.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1);
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                or JsonException or FormatException or KeyNotFoundException or InvalidOperationException or IOException)
            {
                logger.LogDebug(ex, "Public media lookup unavailable");
                return null;
            }
        });

    private static async Task<JsonElement> ReadAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? Text(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Join(JsonElement obj, string key, string? field = null)
    {
        if (!obj.TryGetProperty(key, out var array) || array.ValueKind != JsonValueKind.Array) return null;
        var values = array.EnumerateArray().Take(3).Select(v => field == null ? v.GetString() : Text(v, field));
        return string.Join(", ", values.Where(v => !string.IsNullOrWhiteSpace(v)));
    }
}
