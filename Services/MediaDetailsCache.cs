using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace personal_website_blazor.Services;

public sealed class MediaDetailsCache(IMemoryCache memory, TimeProvider clock, IConfiguration config,
    ILogger<MediaDetailsCache> logger)
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromDays(7);
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(15);
    private readonly string _directory = config["Media:CachePath"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sametcc.me", "media");
    private readonly Lock _gate = new();

    private sealed record Snapshot(DateTimeOffset FetchedAt, MediaDetails Details);

    private sealed class Slot(Snapshot? snapshot)
    {
        public Snapshot? Current = snapshot;
        public DateTimeOffset RetryAfter;
        public Task<MediaDetails?>? Pending;
    }

    public async Task<MediaDetails?> GetAsync(string key, Func<Task<MediaDetails?>> fetch)
    {
        // IMemoryCache factories can run concurrently. Share the initial disk read as well as the refresh.
        Lazy<Task<Slot>> pendingSlot;
        lock (_gate)
        {
            pendingSlot = memory.GetOrCreate("activity-media/" + key, entry =>
            {
                entry.SlidingExpiration = TimeSpan.FromHours(1);
                return new Lazy<Task<Slot>>(() => LoadAsync(key));
            })!;
        }

        var slot = await pendingSlot.Value.ConfigureAwait(false);
        Task<MediaDetails?> pending;
        lock (slot)
        {
            var now = clock.GetUtcNow();
            var current = slot.Current;
            if (current != null && now - current.FetchedAt >= MaxAge)
                current = slot.Current = null;

            if (now < slot.RetryAfter || current != null && now - current.FetchedAt < FreshFor)
                return current?.Details;

            // Run independently of the visitor's Blazor circuit. Only a cold miss waits for the API.
            if (slot.Pending is not { IsCompleted: false })
                slot.Pending = Task.Run(() => RefreshAsync(slot, key, fetch));
            if (current != null) return current.Details;
            pending = slot.Pending;
        }
        return await pending.ConfigureAwait(false);
    }

    private async Task<MediaDetails?> RefreshAsync(Slot slot, string key, Func<Task<MediaDetails?>> fetch)
    {
        try
        {
            var result = await fetch();
            if (result != null)
            {
                var snapshot = new Snapshot(clock.GetUtcNow(), result);
                await SaveAsync(key, snapshot);
                lock (slot) slot.Current = snapshot;
                return result;
            }
        }
        catch (Exception ex)
        {
            // A stale hit has no awaiting caller to observe a failed background refresh.
            logger.LogWarning(ex, "Could not refresh public media details");
        }

        lock (slot) slot.RetryAfter = clock.GetUtcNow() + RetryDelay;
        return null;
    }

    private string FilePath(string key) => Path.Combine(_directory,
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".json");

    private async Task<Slot> LoadAsync(string key)
    {
        var path = FilePath(key);
        try
        {
            if (File.Exists(path))
            {
                await using var file = File.OpenRead(path);
                var snapshot = await JsonSerializer.DeserializeAsync<Snapshot>(file);
                if (snapshot?.Details != null && snapshot.FetchedAt <= clock.GetUtcNow())
                    return new Slot(snapshot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Ignoring unreadable media cache entry");
        }
        return new Slot(null);
    }

    private async Task SaveAsync(string key, Snapshot snapshot)
    {
        var path = FilePath(key);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(_directory);
            try
            {
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(snapshot));
                File.Move(temp, path, overwrite: true);
                logger.LogInformation("Saved public media metadata to disk");
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not persist media cache entry, keeping it in memory");
        }
    }
}
