using HtmlAgilityPack;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using personal_website_blazor.Interfaces;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class ContentTagTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/blog")]
    [InlineData("/gist")]
    [InlineData("/project")]
    [InlineData("/content")]
    public async Task TagsAreIndependentLinksOnCardsAndDetails(string index)
    {
        var list = await Load(index);
        var card = list.SelectSingleNode("//article[@class='content-list-card']");
        var detail = card.SelectSingleNode(".//h2/a").GetAttributeValue("href", "");
        var article = await Load(detail);

        foreach (var parent in new[] { card, article.SelectSingleNode("//div[contains(@class,'tag-list')]") })
        {
            var tags = parent.SelectNodes(".//a[@class='content-tag']");
            Assert.NotEmpty(tags);
            foreach (var tag in tags)
            {
                var label = HtmlEntity.DeEntitize(tag.InnerText).TrimStart('#');
                Assert.Equal("/content?tag=" + Uri.EscapeDataString(label), tag.GetAttributeValue("href", ""));
                Assert.Null(tag.SelectSingleNode("ancestor::a"));
            }
        }
    }

    [Theory]
    [InlineData("C#")]
    [InlineData("webview2")]
    [InlineData("Job Search")]
    public async Task ProjectsMatchWholeTagsIncludingThoseOutsideThePreview(string tag)
    {
        var posts = await factory.Services.GetRequiredService<IContentService>().GetPostMetadataListAsync("projects");
        var expected = posts.Where(p => p.Tags.Concat(p.Technologies).Concat(p.Topics)
                .Contains(tag, StringComparer.OrdinalIgnoreCase))
            .Select(p => "/project/" + p.Slug).Order().ToArray();
        Assert.NotEmpty(expected);
        var doc = await Load("/project?tag=" + Uri.EscapeDataString(tag));
        var cards = doc.SelectNodes("//article[@class='content-list-card']");
        Assert.Equal(expected, cards.Select(c => c.SelectSingleNode(".//h2/a").GetAttributeValue("href", "")).Order());
        Assert.NotNull(doc.SelectSingleNode("//a[contains(@class,'active-tag') and @href='/project']"));
    }

    [Theory]
    [InlineData("React")]
    [InlineData("Silent Hill")]
    [InlineData("C#")]
    public async Task ArchiveMatchesTagsAcrossAllSections(string tag)
    {
        var service = factory.Services.GetRequiredService<IContentService>();
        var expected = new List<string>();
        foreach (var (section, route) in new[] { ("posts", "blog"), ("gists", "gist"), ("projects", "project") })
        {
            var posts = await service.GetPostMetadataListAsync(section);
            expected.AddRange(posts.Where(post => post.Tags.Concat(post.Technologies).Concat(post.Topics)
                .Contains(tag, StringComparer.OrdinalIgnoreCase)).Select(post => $"/{route}/{post.Slug}"));
        }

        Assert.NotEmpty(expected);
        var doc = await Load("/content?tag=" + Uri.EscapeDataString(tag));
        var cards = doc.SelectNodes("//article[@class='content-list-card']");
        Assert.Equal(expected.Order(), cards.Select(card => card.SelectSingleNode(".//h2/a").GetAttributeValue("href", "")).Order());
        Assert.NotNull(doc.SelectSingleNode("//a[contains(@class,'active-tag') and @href='/content']"));
    }

    [Fact]
    public async Task TagsWithoutProjectsLeadToMatchingContent()
    {
        var projects = await Load("/project?tag=Silent%20Hill");
        var link = projects.SelectSingleNode("//div[@class='content-index-empty']/a");
        Assert.Equal("/content?tag=Silent%20Hill", link.GetAttributeValue("href", ""));
        var content = await Load(link.GetAttributeValue("href", ""));
        Assert.NotNull(content.SelectSingleNode("//article//h2/a[contains(@href,'tracing-edgar')]"));
    }

    private async Task<HtmlNode> Load(string path)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(await _client.GetStringAsync(path));
        return doc.DocumentNode;
    }
}
