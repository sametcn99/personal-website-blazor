using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Services;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class PublicationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/", 65536)]
    [InlineData("/gist/git-hooks-guide", 8192)]
    [InlineData("/blog/the-frontend-architecture-i-use-every-day", 8192)]
    public async Task InitialStateIsBounded(string path, int limit)
    {
        var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var csp = response.Headers.GetValues("Content-Security-Policy").Single(value => value.Contains("script-src"));
        Assert.Contains("object-src 'none'", csp);
        Assert.DoesNotContain("unsafe-", csp.Split(';').Single(x => x.Contains("script-src")));
        var html = await response.Content.ReadAsStringAsync();
        var state = Regex.Match(html, "<!--Blazor-Server-Component-State:(.*?)-->");
        Assert.InRange(state.Groups[1].Length, 1, limit);
        Assert.DoesNotContain("prismjs", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/blog/absent-article", "text/html", "text/html")]
    [InlineData("/gist/absent-article.md", "*/*", "text/markdown")]
    [InlineData("/project/absent-article", "text/markdown", "text/markdown")]
    [InlineData("/api/content/posts/absent-article", "*/*", "application/problem+json")]
    public async Task MissingArticleHasConsistentStatus(string path, string accept, string type)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Accept", accept);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("text/markdown;q=0", "text/html")]
    [InlineData("text/markdown;q=0.3, text/html;q=0.9", "text/html")]
    [InlineData("text/markdown, text/html", "text/markdown")]
    [InlineData("text/html;q=0.1, text/markdown", "text/markdown")]
    public async Task NegotiationRespectsQuality(string accept, string type)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
        request.Headers.Add("Accept", accept);
        var response = await _client.SendAsync(request);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task FeedAndCatalogCoverPublicationWithoutIndexText()
    {
        var service = factory.Services.GetRequiredService<IContentService>();
        var catalog = await _client.GetByteArrayAsync("/api/content/all");
        Assert.InRange(catalog.Length, 1, 50 * 1024);
        using var document = JsonDocument.Parse(catalog);
        var items = document.RootElement.EnumerateArray().ToDictionary(i => i.GetProperty("href").GetString()!);
        foreach (var section in new[] { "posts", "gists", "projects" })
        {
            foreach (var post in await service.GetPostsAsync(section))
            {
                var item = items.Values.Single(i => i.GetProperty("href").GetString()!.EndsWith("/" + post.Slug)
                    && i.GetProperty("title").GetString() == post.Title);
                Assert.Equal(post.Language, item.GetProperty("language").GetString());
                Assert.Equal("published", item.GetProperty("status").GetString());
                Assert.False(item.TryGetProperty("searchableText", out _));
            }
        }
        var feed = await _client.GetFromJsonAsync<JsonElement>("/feed.json");
        Assert.Equal("https://jsonfeed.org/version/1.1", feed.GetProperty("version").GetString());
        var ids = feed.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("id").GetString()!);
        Assert.Equal(items.Count, ids.Count);
        foreach (var href in items.Keys)
            Assert.NotEmpty(ids["https://sametcc.me" + href].GetProperty("content_text").GetString()!);
    }

    [Fact]
    public async Task IndexIsImmutableAndRequiresValidPublishedMetadata()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var section in new[] { "posts", "gists", "projects" })
                root.CreateSubdirectory("content/" + section);
            var folder = Path.Combine(root.FullName, "content/posts");
            void Write(string name, string fields) => File.WriteAllText(Path.Combine(folder, name + ".mdx"),
                $"---\ntitle: {name}\nlanguage: en\ntags: [example]\n{fields}\n---\n\nİstanbul\n\n<aside>omitted</aside>");
            Write("public", "status: published");
            Write("draft", "status: draft");
            Write("missing", "");
            Write("invalid", "status: [");
            var index = new ContentService(new TestEnvironment(root.FullName), NullLogger<ContentService>.Instance);
            Assert.False(index.IsReady);
            Assert.Equal(1, index.Excluded);
            Assert.Single(await index.GetAllContentsAsync());
            Assert.Single(await index.SearchAsync("İstanbul"));
            foreach (var slug in new[] { "draft", "missing", "invalid" })
            {
                Assert.Null(index.GetMarkdown("posts", slug));
                Assert.Null(await index.GetPostAsync("posts", slug));
            }
            var copy = Assert.Single(await index.GetPostsAsync("posts"));
            Assert.DoesNotContain("<aside", copy.Content);
            Assert.Equal("en", copy.Language);
            copy.Tags[0] = "changed";
            Write("public", "status: draft");
            Assert.Contains("status: published", index.GetMarkdown("posts", "public"));
            Assert.Equal("example", (await index.GetPostAsync("posts", "public"))!.Tags[0]);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("/.well-known/oauth-protected-resource")]
    [InlineData("/.well-known/oauth-authorization-server")]
    public async Task NoUnimplementedAuthorizationMetadata(string path) =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(path)).StatusCode);

    [Fact]
    public async Task McpChecksOriginVersionAndParameters()
    {
        var ping = new { jsonrpc = "2.0", id = 1, method = "ping" };
        using var origin = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(ping) };
        origin.Headers.Add("Origin", "https://example.org");
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(origin)).StatusCode);
        using var version = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(ping) };
        version.Headers.Add("MCP-Protocol-Version", "unknown");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.SendAsync(version)).StatusCode);
        var invalid = await _client.PostAsJsonAsync("/mcp", new { method = "ping" });
        var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(-32600, error.GetProperty("error").GetProperty("code").GetInt32());
        var large = await _client.PostAsJsonAsync("/mcp", new { ping.jsonrpc, ping.method, ping.id, @params = new { values = new int[33] } });
        error = await large.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(-32602, error.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task RateBudgetCoversSearchAndLeavesHealthAvailable()
    {
        await using var site = factory.WithWebHostBuilder(_ => { });
        using var client = site.CreateClient();
        for (var i = 0; i < 120; i++)
            using (var result = await client.GetAsync("/api/content/search")) result.EnsureSuccessStatusCode();
        using var blocked = await client.GetAsync("/.well-known/search?q=test");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal("Healthy", await client.GetStringAsync("/health/ready"));
    }

    private sealed class TestEnvironment(string root) : IWebHostEnvironment
    {
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Tests";
        public string WebRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
