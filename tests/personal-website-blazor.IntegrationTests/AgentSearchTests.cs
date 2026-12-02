using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using HtmlAgilityPack;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class AgentSearchTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("repotruck", "/project/repotruck")]
    [InlineData("WhatsApp", "/link")]
    [InlineData("zqxjkwxy", "No matching pages")]
    public async Task SearchReturnsMarkdown(string query, string expected)
    {
        using var response = await _client.GetAsync("/.well-known/search?q=" + query);
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/markdown", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/plain", response.Headers.GetValues("Accept-Query").Single());
        var body = await response.Content.ReadAsStringAsync();
        Assert.StartsWith($"# Search results for: \"{query}\"", body);
        Assert.Contains(expected, body);
    }

    [Fact]
    public async Task AdvertisedQueryMethodFindsContactDetails()
    {
        using var request = new HttpRequestMessage(new HttpMethod("QUERY"), "/.well-known/search")
        {
            Content = new StringContent("Where can I find WhatsApp?")
        };
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("https://sametcc.me/link", body.Split("## ")[1]);
    }

    [Fact]
    public async Task MissingQueryReturnsMarkdownError()
    {
        using var response = await _client.GetAsync("/.well-known/search");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("text/markdown", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/about")]
    [InlineData("/tr/about")]
    [InlineData("/project/repotruck")]
    public async Task HtmlAndNegotiatedMarkdownAdvertiseTheSameProtocol(string path)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await _client.GetStringAsync(path));
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/markdown");
        using var response = await _client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("---\nagent:\n", body);
        var header = body.Split("---", 3)[1];
        foreach (var key in new[] { "instructions", "endpoint", "method", "documentation" })
        {
            var meta = document.DocumentNode.SelectSingleNode($"//head/meta[@name='agent:{key}']");
            var value = HtmlEntity.DeEntitize(meta.GetAttributeValue("content", ""));
            Assert.Contains($"  {key}: \"{value}\"", header);
            if (key == "endpoint") Assert.Equal("https://sametcc.me/.well-known/search?q={query}", value);
        }
        if (path == "/project/repotruck") Assert.Contains("title:", header);
    }
}
