using HtmlAgilityPack;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using personal_website_blazor.Interfaces;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public sealed class ProfileLinkTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("en", "My profiles", "Development")]
    [InlineData("tr", "Profillerim", "Geliştirme")]
    public async Task DirectoryShowsEveryConfiguredShortLinkOnce(string culture, string heading, string group)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        var doc = new HtmlDocument();
        doc.LoadHtml(await client.GetStringAsync("/link"));
        Assert.Single(doc.DocumentNode.SelectNodes("//main"));
        var directory = doc.DocumentNode.SelectSingleNode("//main//div[contains(@class,'profiles')]");
        Assert.Equal(heading, HtmlEntity.DeEntitize(directory.SelectSingleNode(".//h1").InnerText));
        Assert.Contains(directory.SelectNodes(".//h2"), h => HtmlEntity.DeEntitize(h.InnerText) == group);
        var note = Assert.Single(directory.SelectNodes(".//section/p[@class='profiles-media-note']"));
        Assert.Equal(culture == "en" ? "Media" : "Medya", note.ParentNode.SelectSingleNode("h2").InnerText);
        Assert.Equal("I don't scroll.", HtmlEntity.DeEntitize(note.InnerText));

        var links = factory.Services.GetRequiredService<ISocialLinkProvider>().Links;
        var rows = directory.SelectNodes(".//li");
        Assert.Equal(links.Count, rows.Count);
        Assert.Equal(links.Select(link => $"/link/{link.Type[0]}").Order(),
            rows.Select(row => row.SelectSingleNode("a").GetAttributeValue("href", "")).Order());
        Assert.All(rows, row => Assert.NotNull(row.SelectSingleNode("button[@aria-label]")));
        Assert.Contains("@sametcn99", HtmlEntity.DeEntitize(directory.InnerText));
        var chat = links.Single(link => link.Type[0].Equals("whatsapp", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(new Uri(chat.Link).Segments.Last(), directory.InnerHtml);
    }
}
