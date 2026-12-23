using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HtmlAgilityPack;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public sealed class ProfileNavigationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string PersonId = "https://sametcc.me/#samet-can-cincik";
    private readonly HttpClient _client;

    public ProfileNavigationTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Theory]
    [InlineData("/about", "en", "tr", "Software Developer", "Led the redesign")]
    [InlineData("/tr/about", "tr", "en", "Yazılım Geliştirici", "yeniden tasarım ve geliştirme sürecini yönettim")]
    public async Task ProfileRoute_PinsLanguageAndPublishesReciprocalMetadata(
        string path, string language, string browserLanguage, string title, string experience)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{path}?source=test");
        request.Headers.AcceptLanguage.ParseAdd(browserLanguage);
        request.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{browserLanguage}%7Cuic%3D{browserLanguage}");

        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(language, Assert.Single(response.Content.Headers.ContentLanguage));

        var document = await ReadHtmlAsync(response);
        Assert.Equal(language, document.DocumentNode.SelectSingleNode("//html").GetAttributeValue("lang", ""));
        Assert.Equal($"https://sametcc.me{path}", GetHeadLink(document, "rel='canonical'"));
        Assert.Equal("https://sametcc.me/about", GetHeadLink(document, "rel='alternate' and @hreflang='en'"));
        Assert.Equal("https://sametcc.me/tr/about", GetHeadLink(document, "rel='alternate' and @hreflang='tr'"));
        Assert.NotNull(document.DocumentNode.SelectSingleNode($"//footer//a[@href='{path}']"));

        var profile = HtmlEntity.DeEntitize(document.DocumentNode.SelectSingleNode("//article").InnerText);
        Assert.Contains(title, profile);
        Assert.Contains(experience, profile);

        using var schema = ReadSchema(document);
        Assert.Equal(PersonId, schema.RootElement.GetProperty("mainEntity").GetProperty("@id").GetString());
    }

    [Theory]
    [InlineData("/tr/about", "/blog/projeler-icin-ortak-developer-ve-ai-dokumantasyonu")]
    [InlineData("/about", "/blog/hype-driven-development")]
    [InlineData("/about", "/link")]
    [InlineData("/tr/about", "/link")]
    [InlineData("/cv", "/link")]
    [InlineData("/timeline", "/cv")]
    [InlineData("/project/htwind", "/project/electron-widgets")]
    [InlineData("/gist/git-clone-repo-tui", "/project/repotruck")]
    public async Task ContextualLinks_AppearInThePageBodyAndMarkdown(string path, string target)
    {
        using var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var document = await ReadHtmlAsync(response);
        Assert.NotNull(document.DocumentNode.SelectSingleNode($"//article//a[@href='{target}']"));

        using var markdown = await _client.GetAsync(path + ".md");
        Assert.Equal("text/markdown", markdown.Content.Headers.ContentType?.MediaType);
        var body = await markdown.Content.ReadAsStringAsync();
        Assert.Matches(@"\]\(" + target + @"(?:\.md)?\)", body);
        using var destination = await _client.GetAsync(target + ".md");
        Assert.Equal("text/markdown", destination.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Sitemap_ContainsBothProfileUrlsWithoutLanguageActions()
    {
        using var response = await _client.GetAsync("/sitemap.xml");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var urls = XDocument.Parse(await response.Content.ReadAsStringAsync())
            .Descendants(XName.Get("loc", "http://www.sitemaps.org/schemas/sitemap/0.9"))
            .Select(node => new Uri(node.Value).AbsolutePath)
            .ToArray();
        Assert.Single(urls, url => url == "/about");
        Assert.Single(urls, url => url == "/tr/about");
        Assert.DoesNotContain(urls, url => url.StartsWith("/set-language", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/blog/hype-driven-development")]
    [InlineData("/blog/projeler-icin-ortak-developer-ve-ai-dokumantasyonu")]
    [InlineData("/gist/git-hooks-guide")]
    [InlineData("/project/repotruck")]
    public async Task PublishedPage_ShowsPlainAuthorAndKeepsSharedPersonId(string path)
    {
        using var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var document = await ReadHtmlAsync(response);
        var author = document.DocumentNode.SelectSingleNode("//span[@class='byline']");
        Assert.Equal("Samet Can Cıncık", HtmlEntity.DeEntitize(author.InnerText));
        Assert.Null(author.SelectSingleNode("ancestor::a"));
        Assert.Null(document.DocumentNode.SelectSingleNode("//a[@rel='author']"));

        using var schema = ReadSchema(document);
        var person = path == "/" ? schema.RootElement : schema.RootElement.GetProperty("author");
        Assert.Equal(PersonId, person.GetProperty("@id").GetString());
    }

    [Fact]
    public async Task HomePage_ServesVersionedComponentStylesAtStablePath()
    {
        var document = await ReadHtmlAsync(await _client.GetAsync("/"));
        var link = document.DocumentNode.SelectSingleNode("//link[@rel='stylesheet' and starts-with(@href,'personal-website-blazor.styles.css?v=')]");
        var url = link.GetAttributeValue("href", "");
        Assert.Matches(@"^personal-website-blazor\.styles\.css\?v=personal-website-blazor\.[a-z0-9]+\.styles\.css$", url);
        using var response = await _client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        var css = await response.Content.ReadAsStringAsync();
        Assert.Contains(".home-intro", css);
        Assert.Contains(".site-header", css);
        Assert.Contains(".footer-grid", css);
    }

    [Theory]
    [InlineData("en", "Latest article")]
    [InlineData("tr", "Son yazı")]
    public async Task HomePage_FeaturesOneArticleWithCoverAndLocalizedLabel(string language, string label)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.AcceptLanguage.ParseAdd(language);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var root = (await ReadHtmlAsync(response)).DocumentNode;
        var feature = root.SelectSingleNode("//section[@aria-labelledby='home-title']");
        Assert.Contains(label, HtmlEntity.DeEntitize(feature.InnerText));
        Assert.NotNull(feature.SelectSingleNode(".//span[@class='byline']"));
        var href = feature.SelectSingleNode(".//h1/a").GetAttributeValue("href", "");
        Assert.StartsWith("/blog/", href);
        var cover = feature.SelectSingleNode($".//a[@href='{href}']/img");
        var coverUrl = cover.GetAttributeValue("src", "");
        Assert.Matches($@"^/content/assets/posts/{Regex.Escape(href.Split('/').Last())}\.[a-z0-9]+\.svg$", coverUrl);
        using var image = await _client.GetAsync(coverUrl);
        Assert.Equal("image/svg+xml", image.Content.Headers.ContentType?.MediaType);
        Assert.Null(root.SelectSingleNode($"//section[@aria-labelledby='recent-writing-title']//a[@href='{href}']"));
        Assert.NotNull(root.SelectSingleNode("//nav[@id='search']//button"));
    }

    [Fact]
    public async Task LanguageForm_UsesPostAndReturnsToLocalizedProfileWithQueryAndFragment()
    {
        using var page = await _client.GetAsync("/about?source=test");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        var document = await ReadHtmlAsync(page);
        Assert.Null(document.DocumentNode.SelectSingleNode("//a[starts-with(@href,'/set-language')]"));
        var form = document.DocumentNode.SelectSingleNode("//form[@action='/set-language' and @method='post']");
        Assert.Equal("/about?source=test", form.SelectSingleNode("input[@name='returnUrl']").GetAttributeValue("value", ""));
        Assert.NotNull(form.SelectSingleNode("button[@type='submit' and @name='culture' and @value='tr']"));
        Assert.NotNull(form.SelectSingleNode("button[@type='submit' and @name='culture' and @value='en']"));
        var token = form.SelectSingleNode("input[@name='__RequestVerificationToken']").GetAttributeValue("value", "");

        using var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["culture"] = "tr",
            ["returnUrl"] = "/about?source=test#experience",
            ["__RequestVerificationToken"] = token,
        });
        using var response = await _client.PostAsync("/set-language", request);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/tr/about?source=test#experience", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), header => header.StartsWith(".AspNetCore.Culture="));

        using var home = await _client.GetAsync("/");
        Assert.Equal("tr", Assert.Single(home.Content.Headers.ContentLanguage));
    }

    [Fact]
    public async Task LanguageEndpoint_RejectsMissingTokenAndKeepsLegacyRedirectsWorking()
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["culture"] = "tr" });
        using var rejected = await _client.PostAsync("/set-language", form);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        using var legacy = await _client.GetAsync("/set-language/en?returnUrl=%2Fskills");
        Assert.Equal(HttpStatusCode.Redirect, legacy.StatusCode);
        Assert.Equal("/skills", legacy.Headers.Location?.OriginalString);
    }

    private static async Task<HtmlDocument> ReadHtmlAsync(HttpResponseMessage response)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await response.Content.ReadAsStringAsync());
        return document;
    }

    private static string GetHeadLink(HtmlDocument document, string condition) =>
        document.DocumentNode.SelectSingleNode($"//head/link[@{condition}]").GetAttributeValue("href", "");

    private static JsonDocument ReadSchema(HtmlDocument document)
    {
        var script = document.DocumentNode.SelectNodes("//head/script[@type]").Single(node =>
            HtmlEntity.DeEntitize(node.GetAttributeValue("type", "")) == "application/ld+json");
        return JsonDocument.Parse(script.InnerText);
    }
}
