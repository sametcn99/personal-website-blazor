using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Models;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class GitHubResilienceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Current = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(handle(request));
    }

    private WebApplicationFactory<Program> WithUpstream(Clock clock, Func<HttpRequestMessage, HttpResponseMessage> handle)
        => factory.WithWebHostBuilder(host => host.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            foreach (var client in new[] { "GitHub", "Readme", "project-metrics" })
                services.AddHttpClient(client).ConfigurePrimaryHttpMessageHandler(() => new Handler(handle));
        }));

    [Theory]
    [InlineData("/api/repos", 429)]
    [InlineData("/api/profile/github", 403)]
    [InlineData("/api/readme", 0)]
    [InlineData("/api/repos", -1)]
    public async Task FailureIsBoundedAndDoesNotAffectReadiness(string uri, int status)
    {
        int calls = 0;
        await using var site = WithUpstream(new Clock(), _ =>
        {
            calls++;
            return status switch
            {
                0 => throw new TaskCanceledException(),
                -1 => throw new HttpRequestException(),
                _ => new HttpResponseMessage((HttpStatusCode)status)
            };
        });
        using var client = site.CreateClient();
        for (var i = 0; i < 2; i++)
        {
            var response = await client.GetAsync(uri);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(TimeSpan.FromMinutes(1), response.Headers.RetryAfter?.Delta);
        }
        Assert.Equal("Healthy", await client.GetStringAsync("/health/ready"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ReadersShareRefreshAndOnlyRecentSuccessCanBeReused()
    {
        var clock = new Clock();
        var calls = 0;
        await using var site = WithUpstream(clock, request =>
        {
            calls++;
            if (calls > 2) return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            var page = request.RequestUri!.Query.EndsWith("page=1") ? Enumerable.Range(1, 100) : [101];
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(page.Select(n => new
                {
                    name = "repo-" + n, stargazers_count = n, html_url = "https://github.com/sametcn99/repo-" + n,
                    updated_at = clock.Current.AddDays(n - 101)
                }))
            };
        });

        using var client = site.CreateClient();
        var readers = await Task.WhenAll(client.GetAsync("/api/repos"), client.GetAsync("/api/repos"));
        foreach (var response in readers)
        {
            var repos = await response.Content.ReadFromJsonAsync<GitHubRepository[]>();
            Assert.Equal(101, repos!.Length);
            Assert.Equal(101, repos[0].StargazersCount);
        }
        Assert.Equal(2, calls);
        clock.Current += TimeSpan.FromMinutes(11);
        var stale = await client.GetAsync("/api/repos");
        stale.EnsureSuccessStatusCode();
        Assert.NotNull(stale.Content.Headers.LastModified);
        Assert.Equal(readers[0].Content.Headers.LastModified, stale.Content.Headers.LastModified);
        Assert.Equal(3, calls);
        clock.Current += TimeSpan.FromDays(1);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/repos")).StatusCode);
    }

    [Fact]
    public async Task ProjectRenderingNeedsNoProviderCall()
    {
        var calls = 0;
        await using var site = WithUpstream(new Clock(), _ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var client = site.CreateClient();
        Assert.Contains("repotruck", await client.GetStringAsync("/project"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("repotruck", await client.GetStringAsync("/project/repotruck"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task BackgroundRefreshPublishesCompleteProjectSnapshot()
    {
        var clock = new Clock();
        int releaseRequests = 0;
        await using var site = WithUpstream(clock, request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/releases")) Interlocked.Increment(ref releaseRequests);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = uri.AbsolutePath switch
                {
                    "/users/sametcn99/repos" => JsonContent.Create(new[] { new { name = "repotruck", stargazers_count = 73 } }),
                    "/repos/sametcn99/repotruck/releases" => JsonContent.Create(new[] {
                        new { tag_name = "v1.2.3", draft = false, created_at = clock.Current, assets = new[] { new { download_count = 45 } } },
                        new { tag_name = "private", draft = true, created_at = clock.Current, assets = new[] { new { download_count = 1 } } }
                    }),
                    _ => JsonContent.Create(new { downloads = 97 })
                }
            };
        });
        using var client = site.CreateClient();
        var worker = site.Services.GetRequiredService<Services.ProjectMetricsService>();
        await worker.StartAsync(default);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (worker.GetMetrics("repotruck") == null) await Task.Delay(10, limit.Token);
            var metrics = worker.GetMetrics("repotruck")!;
            Assert.Equal(1, metrics.ReleaseCount);
            Assert.Equal(45, metrics.TotalReleaseDownloads);
            Assert.Equal(97, metrics.NpmMonthlyDownloads);
            var html = await client.GetStringAsync("/project/repotruck");
            Assert.Contains("v1.2.3", html);
            Assert.Contains("★ 73", html);
            Assert.Equal(1, releaseRequests);
            clock.Current += TimeSpan.FromHours(25);
            Assert.Null(worker.GetMetrics("repotruck"));
        }
        finally { await worker.StopAsync(default); }
    }
}
