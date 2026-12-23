using System.Xml.Linq;
using HtmlAgilityPack;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using personal_website_blazor.Interfaces;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class ContactPageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("en", "Write Me", "Direct messages")]
    [InlineData("tr", "Bana Yaz", "Doğrudan mesaj")]
    public async Task ContactPage_HasLocalizedNavigationAndDirectChannels(string culture, string title, string section)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/contact");
        request.Headers.AcceptLanguage.ParseAdd(culture);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var doc = new HtmlDocument();
        doc.LoadHtml(await response.Content.ReadAsStringAsync());
        var nav = doc.DocumentNode.SelectSingleNode("//nav[@id='site-navigation']//a[@href='/contact']");
        Assert.Equal(title, nav.InnerText);
        Assert.Null(doc.DocumentNode.SelectSingleNode("//nav[@id='site-navigation']//a[@href='/readme' or @href='/about' or @href='/tr/about']"));
        Assert.NotNull(doc.DocumentNode.SelectSingleNode("//footer//a[@href='/readme']"));
        Assert.Equal("page", nav.GetAttributeValue("aria-current", ""));
        Assert.Single(doc.DocumentNode.SelectNodes("//main"));
        var main = doc.DocumentNode.SelectSingleNode("//div[contains(@class,'contact-page')]");
        Assert.Equal(title, main.SelectSingleNode(".//h1").InnerText);
        Assert.Contains(section, HtmlEntity.DeEntitize(main.InnerText));

        var links = factory.Services.GetRequiredService<ISocialLinkProvider>().Links;
        var destinations = main.SelectNodes(".//a[@href]").Select(a => a.GetAttributeValue("href", "")).ToList();
        foreach (var key in new[] { "mail", "telegram", "whatsapp", "linkedin", "github", "codeberg" })
        {
            var channel = links.Single(link => link.Type.Contains(key, StringComparer.OrdinalIgnoreCase));
            Assert.Single(destinations, destination => destination == channel.Link);
        }
        Assert.Contains("/link", destinations);
        Assert.DoesNotContain("/support", destinations);
    }

    [Fact]
    public async Task ContactPage_HasMarkdownAndSitemapEntry()
    {
        var markdown = await _client.GetStringAsync("/contact.md");
        foreach (var link in factory.Services.GetRequiredService<ISocialLinkProvider>().ContactLinks)
            Assert.Contains($"({link.Link})", markdown);

        var sitemap = XDocument.Parse(await _client.GetStringAsync("/sitemap.xml"));
        var urls = sitemap.Descendants(XName.Get("loc", "http://www.sitemaps.org/schemas/sitemap/0.9"));
        Assert.Single(urls, node => new Uri(node.Value).AbsolutePath == "/contact");
    }
}
