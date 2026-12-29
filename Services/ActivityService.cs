using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using personal_website_blazor.Utilities;

namespace personal_website_blazor.Services;

public sealed record ArchiveSource(string Category, string ShareId, string Diary)
{
    public string Url => "https://outline.sametcc.me/s/" + ShareId;
}

public sealed class ActivityService(IHttpClientFactory clients, IConfiguration config,
    ILogger<ActivityService> logger) : BackgroundService
{
    public static readonly ArchiveSource[] Sources =
    [
        new("films", "aa4fc647-edb6-45d3-a3d1-96b2e664c3bb", "Viewing Diary"),
        new("series", "480b4b78-e8bd-4062-bc02-224b7e9797fb", "Viewing Diary"),
        new("games", "d24a7dc8-4812-4d4e-b2a2-21da6930ee20", "Playing Diary")
    ];
    public const string LifeShare = "73b5679f-5443-45fe-9a3f-789201988c28";
    private const string NowShare = "5de96804-6c64-45f6-82e0-c95aca05e63a";
    private readonly string _directory = config["Activity:CachePath"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sametcc.me", "activity");
    private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Dictionary<string, DiaryEntry[]> _archives = new();
    private volatile Dictionary<string, ArchiveList[]> _lists = new();
    private volatile string? _now;

    public bool LifeAvailable => _archives.ContainsKey("life");

    public async Task<DiaryEntry[]?> EntriesAsync(string category = "activity")
    {
        await EnsureStartedAsync();
        var snapshot = _archives;
        if (category != "activity") return snapshot.GetValueOrDefault(category);
        if (Sources.Any(source => !snapshot.ContainsKey(source.Category))) return null;
        return snapshot.Values.SelectMany(x => x).OrderByDescending(e => e.Date).ToArray();
    }

    public async Task<string?> NowAsync()
    {
        await EnsureStartedAsync();
        return _now is { } markdown ? PublishedHtml.Render(markdown) : null;
    }

    public async Task<ArchiveList[]> ListsAsync()
    {
        await EnsureStartedAsync();
        return _lists.Values.SelectMany(lists => lists).ToArray();
    }

    private async Task EnsureStartedAsync()
    {
        _requested.TrySetResult();
        try { await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { /* The first refresh continues in the background. */ }
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        // No network calls during content validation or when only the blog is used.
        await _requested.Task.WaitAsync(token);
        var initial = new Dictionary<string, DiaryEntry[]>();
        var initialLists = new Dictionary<string, ArchiveList[]>();
        foreach (var source in Sources)
        {
            if (ReadCache<DiaryEntry[]>(source.ShareId) is { } entries)
                initial[source.Category] = entries;
            if (ReadCache<ArchiveList[]>(source.ShareId + "-lists") is { } lists)
                initialLists[source.Category] = lists;
        }
        if (ReadCache<DiaryEntry[]>(LifeShare) is { } life) initial["life"] = life;
        _archives = initial;
        _lists = initialLists;
        _now = ReadCache<string>(NowShare);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            using var client = clients.CreateClient("OutlinePublic");
            var next = new Dictionary<string, DiaryEntry[]>();
            var nextLists = new Dictionary<string, ArchiveList[]>();
            foreach (var source in Sources)
            {
                var listKey = source.ShareId + "-lists";
                var previousLists = _lists.GetValueOrDefault(source.Category);
                JsonElement[]? documents = null;
                var rows = await RefreshAsync(source.ShareId, _archives.GetValueOrDefault(source.Category), async () =>
                {
                    var info = await PublicDataAsync(client, "shares.info", new { id = source.ShareId }, token);
                    documents = Descendants(info.GetProperty("sharedTree")).ToArray();
                    return await LoadArchiveAsync(client, source, documents, token);
                }, token);
                if (rows != null) next[source.Category] = rows;

                // A broken list must not interrupt the diary or its RSS feed.
                var pages = documents?.Where(d => d.ValueKind == JsonValueKind.Object &&
                    d.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String &&
                    ArchiveListParser.IsListDocument(source.Category, title.GetString()!)).ToArray();
                var lists = previousLists;
                if (pages is { Length: > 0 })
                    lists = await RefreshAsync(listKey, previousLists, () => LoadListsAsync(client, source, pages, token), token);
                else if (documents != null || rows == null)
                {
                    lists = null;
                    if (previousLists != null) RemoveCache(listKey);
                }
                if (lists != null) nextLists[source.Category] = lists;
            }
            // Life is a single document, independent of the three collection trees.
            var updates = await RefreshAsync(LifeShare, _archives.GetValueOrDefault("life"), async () =>
                LifeUpdateParser.Parse(await DocumentAsync(client, LifeShare, null, token)), token);
            if (updates != null) next["life"] = updates;
            _archives = next;
            _lists = nextLists;
            _now = await RefreshAsync(NowShare, _now, () => DocumentAsync(client, NowShare, null, token), token);
            _ready.TrySetResult();
        } while (await timer.WaitForNextTickAsync(token));
    }

    private async Task<T?> RefreshAsync<T>(string key, T? previous, Func<Task<T>> load, CancellationToken token)
        where T : class
    {
        T? current;
        try { current = await load(); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or
            HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            // A withdrawn share must not continue to be served as an offline snapshot.
            current = null;
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not refresh public Outline share {Share}", key);
            return previous;
        }

        try
        {
            if (current == null) RemoveCache(key);
            else await SaveAsync(key, current, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not update local activity cache");
        }
        return current;
    }

    private void RemoveCache(string key)
    {
        try { File.Delete(Path.Combine(_directory, key + ".json")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not clear activity cache");
        }
    }

    private static async Task<ArchiveList[]> LoadListsAsync(HttpClient client, ArchiveSource source,
        JsonElement[] pages, CancellationToken token)
    {
        var tables = new List<ArchiveList>();
        foreach (var page in pages)
        {
            var markdown = await DocumentAsync(client, source.ShareId, page.GetProperty("id").GetString(), token);
            tables.AddRange(ArchiveListParser.Parse(source.Category, page.GetProperty("title").GetString()!, markdown));
        }
        return ArchiveListParser.Combine(tables);
    }

    private static async Task<DiaryEntry[]> LoadArchiveAsync(HttpClient client, ArchiveSource source,
        JsonElement[] documents, CancellationToken token)
    {
        var diaries = documents
            .Where(node => Regex.IsMatch(node.GetProperty("title").GetString() ?? "", $"^{source.Diary} · [0-9]{{4}}$"))
            .ToArray();
        if (diaries.Length == 0) return [];
        var rows = new List<DiaryEntry>();
        foreach (var diary in diaries)
        {
            var markdown = await DocumentAsync(client, source.ShareId, diary.GetProperty("id").GetString(), token);
            rows.AddRange(DiaryParser.Parse(source.Category, markdown));
        }
        return rows.DistinctBy(entry => entry.Id).OrderByDescending(entry => entry.Date).ToArray();
    }

    private static IEnumerable<JsonElement> Descendants(JsonElement node)
    {
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) yield break;
        foreach (var child in children.EnumerateArray())
        {
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }

    private static async Task<string> DocumentAsync(HttpClient client, string shareId, string? id, CancellationToken token)
    {
        var data = await PublicDataAsync(client, "documents.info", id == null ? new { shareId } : new { shareId, id }, token);
        return data.GetProperty("document").GetProperty("text").GetString() ?? throw new InvalidDataException("Missing Markdown");
    }

    private static async Task<JsonElement> PublicDataAsync(HttpClient client, string method, object body, CancellationToken token)
    {
        using var response = await client.PostAsJsonAsync(method, body, token);
        if (response.StatusCode == HttpStatusCode.NoContent)
            throw new HttpRequestException("No public share", null, HttpStatusCode.NotFound);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("data");
    }

    private T? ReadCache<T>(string key) where T : class
    {
        var path = Path.Combine(_directory, key + ".json");
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Ignoring unreadable activity cache");
            return null;
        }
    }

    private async Task SaveAsync<T>(string key, T value, CancellationToken token)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, key + ".json");
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value), token);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
