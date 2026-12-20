using System.Text.Json;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Models;
using personal_website_blazor.Utilities;

namespace personal_website_blazor.Services;

// Only the site owner's public data belongs in these three shared slots.
public sealed class GitHubService(IHttpClientFactory clients, TimeProvider clock,
    IHostApplicationLifetime lifetime, ILogger<GitHubService> logger) : IGitHubService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private readonly Snapshot<List<GitHubRepository>> _repos = new();
    private readonly Snapshot<GitHubProfile> _profile = new();
    private readonly Snapshot<ReadmeContent> _readme = new();
    public DateTimeOffset? RepositoriesAsOf => _repos.AsOf;
    public DateTimeOffset? ProfileAsOf => _profile.AsOf;

    private static void RequireOwner(string username)
    {
        if (!username.Equals("sametcn99", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only the public site owner is supported.", nameof(username));
    }

    public async Task<List<GitHubRepository>> GetUserRepositoriesAsync(string username, int perPage = int.MaxValue)
    {
        RequireOwner(username);
        var repos = await Get(_repos, "repositories", TimeSpan.FromMinutes(10), async token =>
        {
            var records = await Pages<Repo>("users/sametcn99/repos?type=owner&sort=updated", token);
            return records.Where(x => !x.Private).Select(x => new GitHubRepository
            {
                Name = x.Name, Description = x.Description, Language = x.Language, Fork = x.Fork,
                Archived = x.Archived, StargazersCount = x.StargazersCount, ForksCount = x.ForksCount,
                OpenIssuesCount = x.OpenIssuesCount, WatchersCount = x.SubscribersCount, Size = x.Size,
                Homepage = x.Homepage, DefaultBranch = x.DefaultBranch, License = x.License?.Name,
                CloneUrl = x.CloneUrl, SshUrl = x.SshUrl, Topics = x.Topics ?? [], HtmlUrl = x.HtmlUrl,
                CreatedAt = x.CreatedAt, UpdatedAt = x.UpdatedAt, PushedAt = x.PushedAt
            }).DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.UpdatedAt).ToList();
        });
        return repos.Take(Math.Max(1, perPage)).ToList();
    }

    public async Task<GitHubProfile?> GetUserProfileAsync(string username)
    {
        RequireOwner(username);
        return await Get(_profile, "profile", TimeSpan.FromMinutes(15), async token =>
            await clients.CreateClient("GitHub").GetFromJsonAsync<GitHubProfile>("users/sametcn99", Json, token)
                ?? throw new InvalidDataException());
    }

    public Task<ReadmeContent> GetReadmeAsync() =>
        Get(_readme, "README", TimeSpan.FromHours(12), async token =>
        {
            var text = await clients.CreateClient("Readme").GetStringAsync(
                "https://raw.githubusercontent.com/sametcn99/sametcn99/main/README.md", token);
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException();
            return new ReadmeContent(text, PublishedHtml.Render(text), clock.GetUtcNow());
        });

    public async Task<RepositoryInsights?> GetRepositoryInsightsAsync(string owner, string name,
        CancellationToken cancellationToken = default)
    {
        var releases = await Pages<Release>(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}/releases?", cancellationToken);
        releases.RemoveAll(r => r.Draft);
        var latest = releases.MaxBy(x => x.PublishedAt ?? x.CreatedAt);
        return new RepositoryInsights
        {
            ReleaseCount = releases.Count, LatestReleaseTag = latest?.TagName,
            LatestReleaseAt = (latest?.PublishedAt ?? latest?.CreatedAt)?.UtcDateTime,
            TotalReleaseDownloads = releases.Sum(r => r.Assets.Sum(a => a.DownloadCount))
        };
    }

    private async Task<List<T>> Pages<T>(string path, CancellationToken token)
    {
        var client = clients.CreateClient("GitHub");
        var result = new List<T>();
        for (var page = 1; ; page++)
        {
            var url = $"{path}{(path.EndsWith('?') ? "" : "&")}per_page=100&page={page}";
            var batch = await client.GetFromJsonAsync<List<T>>(url, Json, token) ?? throw new InvalidDataException();
            result.AddRange(batch);
            if (batch.Count < 100) return result;
        }
    }

    private async Task<T> Get<T>(Snapshot<T> slot, string source, TimeSpan ttl,
        Func<CancellationToken, Task<T>> fetch) where T : class
    {
        await slot.Gate.WaitAsync(lifetime.ApplicationStopping);
        try
        {
            var now = clock.GetUtcNow();
            if (slot.NextAttempt <= now)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                try
                {
                    slot.Value = await fetch(timeout.Token);
                    slot.AsOf = clock.GetUtcNow();
                    slot.NextAttempt = slot.AsOf.Value + ttl;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
                {
                    slot.NextAttempt = clock.GetUtcNow().AddMinutes(1);
                    logger.LogWarning("GitHub {Source} refresh failed ({Type}). Last success {AsOf}",
                        source, ex.GetType().Name, slot.AsOf);
                }
            }
            if (slot.Value != null && clock.GetUtcNow() - slot.AsOf < TimeSpan.FromHours(24))
                return slot.Value;
            throw new GitHubUnavailableException();
        }
        finally { slot.Gate.Release(); }
    }

    private sealed class Snapshot<T> where T : class
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public T? Value;
        private long _asOfTicks;
        public DateTimeOffset? AsOf
        {
            get
            {
                var ticks = Interlocked.Read(ref _asOfTicks);
                return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
            }
            set => Interlocked.Exchange(ref _asOfTicks, value?.UtcTicks ?? 0);
        }
        public DateTimeOffset NextAttempt;
    }

    private sealed record Repo(string Name, string? Description, string? Language, bool Fork, bool Archived,
        int StargazersCount, int ForksCount, int OpenIssuesCount, int SubscribersCount, long Size,
        string? Homepage, string? DefaultBranch, RepoLicense? License, string? CloneUrl, string? SshUrl,
        string[]? Topics, string HtmlUrl, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt,
        DateTimeOffset? PushedAt, bool Private);
    private sealed record RepoLicense(string? Name);
    private sealed record Release(bool Draft, string TagName, DateTimeOffset? PublishedAt, DateTimeOffset CreatedAt, Asset[] Assets);
    private sealed record Asset(long DownloadCount);
}

public sealed class GitHubUnavailableException : Exception;
