using personal_website_blazor.Interfaces;
using personal_website_blazor.Models;

namespace personal_website_blazor.Services;

// Refresh on one background worker. Rendering never waits on GitHub releases or npm.
public sealed class ProjectMetricsService(IContentService content, IGitHubService github,
    IHttpClientFactory clients, TimeProvider clock, ILogger<ProjectMetricsService> logger)
    : BackgroundService, IProjectMetricsService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProjectMetrics> _metrics = new();

    public ProjectMetrics? GetMetrics(string slug) =>
        _metrics.TryGetValue(slug, out var value) &&
        clock.GetUtcNow().UtcDateTime - value.RetrievedAt < TimeSpan.FromHours(24) ? value : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(45), clock);
        do
        {
            try { await RefreshAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { logger.LogWarning(e, "Project metrics refresh interrupted"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RefreshAsync(CancellationToken stoppingToken)
    {
        var projects = await content.GetPostMetadataListAsync("projects");
        List<GitHubRepository> repos = [];
        try { repos = await github.GetUserRepositoriesAsync("sametcn99"); }
        catch (GitHubUnavailableException) { logger.LogWarning("GitHub unavailable, retaining previous metrics"); }

        var releaseQuotaReached = false;
        foreach (var project in projects)
        {
            stoppingToken.ThrowIfCancellationRequested();
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            budget.CancelAfter(TimeSpan.FromSeconds(10));
            var metrics = new ProjectMetrics { RetrievedAt = clock.GetUtcNow().UtcDateTime };
            if (project.Repo?.Split('/') is [var owner, var name])
            {
                var repo = repos.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(owner, "sametcn99", StringComparison.OrdinalIgnoreCase));
                if (repo != null)
                {
                    if (github.RepositoriesAsOf is { } asOf) metrics.RetrievedAt = asOf.UtcDateTime;
                    metrics.Stars = repo.StargazersCount;
                    metrics.Forks = repo.ForksCount;
                    if (releaseQuotaReached && GetMetrics(project.Slug) != null) continue;
                    try
                    {
                        var info = releaseQuotaReached ? null : await github.GetRepositoryInsightsAsync(owner, name, budget.Token);
                        if (info != null)
                        {
                            metrics.ReleaseCount = info.ReleaseCount;
                            metrics.LatestReleaseTag = info.LatestReleaseTag;
                            metrics.LatestReleaseAt = info.LatestReleaseAt;
                            metrics.TotalReleaseDownloads = info.TotalReleaseDownloads;
                        }
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests })
                            releaseQuotaReached = true;
                        logger.LogWarning("Release refresh failed for {Slug} ({Type})", project.Slug, ex.GetType().Name);
                        if (GetMetrics(project.Slug) != null) continue;
                    }
                }
                else if (GetMetrics(project.Slug) != null) continue;
            }

            if (!string.IsNullOrWhiteSpace(project.NpmPackage))
            {
                try
                {
                    var response = await clients.CreateClient("project-metrics").GetFromJsonAsync<NpmDownloads>(
                        $"https://api.npmjs.org/downloads/point/last-month/{Uri.EscapeDataString(project.NpmPackage)}", budget.Token);
                    metrics.NpmMonthlyDownloads = response?.Downloads;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("npm refresh failed for {Slug} ({Type})", project.Slug, ex.GetType().Name);
                    if (GetMetrics(project.Slug) != null) continue;
                }
            }

            if (metrics.ReleaseCount > 0 || metrics.Stars > 0 || metrics.NpmMonthlyDownloads.HasValue)
                _metrics[project.Slug] = metrics;
        }
        logger.LogInformation("Project metrics refresh finished at {Time} with {Count} records", clock.GetUtcNow(), _metrics.Count);
    }

    private sealed record NpmDownloads(long Downloads);
}
