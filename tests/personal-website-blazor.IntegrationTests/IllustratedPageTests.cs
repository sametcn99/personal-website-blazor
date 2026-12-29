using System.Net.Http.Json;
using System.Xml.Linq;
using HtmlAgilityPack;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class IllustratedPageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class GitHubStub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage
            {
                Content = JsonContent.Create(new[] { new { name = "example", html_url = "https://github.com/sametcn99/example" } })
            });
    }

    [Theory]
    [InlineData("/blog", "typewriter")]
    [InlineData("/gist", "terminal")]
    [InlineData("/project", "circuit-board")]
    [InlineData("/content", "card-index")]
    [InlineData("/link", "profiles")]
    [InlineData("/repo", "repositories")]
    [InlineData("/contact", "letter")]
    [InlineData("/support", "notebook")]
    [InlineData("/rss", "radio")]
    public async Task IntroHasOneHeadingAndServesDecorativeArtwork(string route, string artwork)
    {
        await using var site = factory.WithWebHostBuilder(host => host.ConfigureServices(services =>
            services.AddHttpClient("GitHub").ConfigurePrimaryHttpMessageHandler(() => new GitHubStub())));
        using var client = site.CreateClient();
        var doc = new HtmlDocument();
        doc.LoadHtml(await client.GetStringAsync(route));

        var main = Assert.Single(doc.DocumentNode.SelectNodes("//main"));
        var heading = Assert.Single(main.SelectNodes(".//h1"));
        var image = Assert.Single(heading.ParentNode.SelectNodes("./img"));
        Assert.Equal("", image.GetAttributeValue("alt", "missing"));
        var src = image.GetAttributeValue("src", "");
        Assert.StartsWith($"images/{artwork}.", src.TrimStart('/'));
        using var response = await client.GetAsync(src);
        response.EnsureSuccessStatusCode();
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        var svg = XElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("0 0 400 275", (string?)svg.Attribute("viewBox"));
    }
}
