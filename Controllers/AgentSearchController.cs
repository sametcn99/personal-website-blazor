using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Utilities;

namespace personal_website_blazor.Controllers;

[ApiController]
[Route(".well-known/search")]
public sealed class AgentSearchController(
    IContentService content, IMarkdownForAgentsService markdown, IMemoryCache cache,
    ILogger<AgentSearchController> logger) : ControllerBase
{
    private static readonly SemaphoreSlim IndexGate = new(1);
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "is", "to", "of", "in", "on", "do", "does", "can", "i", "me", "and",
        "how", "what", "where", "which", "are", "for", "find", "ve", "bir", "ile", "için", "nasıl"
    };

    private sealed record Page(string Path, string Title, string Description, string Body);

    private static readonly (string Path, string Title, string Description)[] SitePages =
    [
        ("/", "Samet Can Cıncık", "Personal website, latest writing and projects."),
        ("/about", "About Samet Can Cıncık", "Biography and professional experience."),
        ("/tr/about", "Samet Can Cıncık hakkında", "Türkçe biyografi ve iş deneyimi."),
        ("/skills", "Skills and expertise", "Technical skills with project examples."),
        ("/timeline", "Career timeline", "Work experience and education."),
        ("/cv", "CV and contact details", "Özgeçmiş, iletişim, telefon, certifications and education."),
        ("/contact", "Write Me", "Contact Samet Can Cıncık by email, direct message or repository issue. İletişim."),
        ("/link", "Links and public accounts", "Contact channels and social profiles."),
        ("/repo", "GitHub repositories", "Directory of public repositories."),
        ("/readme", "GitHub profile README", "Background and current interests."),
        ("/project", "Projects", "Software project archive."),
        ("/gist", "Technical gists", "Guides, scripts and configurations."),
        ("/blog", "Blog posts", "Articles and essays."),
        ("/content", "All content", "Combined archive of writing and projects."),
        ("/support", "Support", "GitHub Sponsors and Buy Me a Coffee."),
        ("/privacy-policy", "Privacy policy", "Data collection, analytics, cookies, retention and privacy rights."),
        ("/rss", "RSS feeds", "Subscribe to updates.")
    ];

    [HttpGet]
    public Task<ContentResult> Get([FromQuery] string? q) => Search(q);

    [AcceptVerbs("QUERY")]
    [Consumes("text/plain")]
    [RequestSizeLimit(1024)]
    public async Task<ContentResult> Query()
    {
        using var reader = new StreamReader(Request.Body);
        return await Search(await reader.ReadToEndAsync(HttpContext.RequestAborted));
    }

    private async Task<ContentResult> Search(string? input)
    {
        var query = input?.Trim();
        if (string.IsNullOrEmpty(query) || query.Length > 200 || query.Any(char.IsControl))
            return Markdown(400, "Supply a search query of 1 to 200 characters on one line.");

        try
        {
            var index = await GetIndex();
            var words = Regex.Matches(query, @"[\p{L}\p{N}+#.]+").Select(match => match.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var terms = words.Where(word => !CommonWords.Contains(word)).ToArray();
            if (terms.Length == 0) terms = words;
            var matches = index.Select(page => (Page: page, Score: Score(page, query, terms)))
                .Where(item => item.Score > 0).OrderByDescending(item => item.Score)
                .ThenBy(item => item.Page.Path, StringComparer.Ordinal).Take(10).ToList();

            var result = new StringBuilder().AppendLine($"# Search results for: \"{Escape(query)}\"").AppendLine();
            foreach (var (page, _) in matches)
            {
                var term = terms.FirstOrDefault(word => Contains(page.Body, word));
                var snippet = term is null ? page.Description : HtmlUtility.GetSnippet(page.Body, term);
                result.AppendLine($"## [{Escape(page.Title)}]({ProfileUrls.SiteOrigin}{page.Path})").AppendLine();
                result.AppendLine(Escape(Regex.Replace(snippet, @"\s+", " "))).AppendLine();
            }
            if (matches.Count == 0)
                result.AppendLine("No matching pages found.");

            Response.Headers["Accept-Query"] = "text/plain";
            return Markdown(200, result.ToString());
        }
        catch (Exception ex) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not load the public search index");
            Response.Headers.RetryAfter = "60";
            return Markdown(503, "Site search is temporarily unavailable.");
        }
    }

    private async Task<List<Page>> GetIndex()
    {
        const string cacheKey = "agent-search-pages";
        if (cache.TryGetValue<List<Page>>(cacheKey, out var pages) && pages != null)
            return pages;

        await IndexGate.WaitAsync(HttpContext.RequestAborted);
        try
        {
            if (cache.TryGetValue<List<Page>>(cacheKey, out pages) && pages != null)
                return pages;
            return cache.Set(cacheKey, await BuildIndex(), TimeSpan.FromMinutes(30));
        }
        finally
        {
            IndexGate.Release();
        }
    }

    private async Task<List<Page>> BuildIndex()
    {
        var pages = (await content.GetAllContentsAsync())
            .Select(item => new Page(item.Href, item.Title, item.Summary,
                string.Join(" ", item.Tags.Concat(item.Topics).Concat(item.Technologies)) + " " + item.SearchableText))
            .ToList();
        foreach (var (path, title, description) in SitePages)
        {
            var body = path is "/about" or "/tr/about" or "/timeline" or "/skills" or "/cv" or "/link" or "/readme" or "/repo"
                ? await markdown.GetPageMarkdownAsync(path) : null;
            pages.Add(new Page(path, title, description, body ?? string.Empty));
        }
        return pages;
    }

    private static int Score(Page page, string query, string[] terms)
    {
        var score = Contains(page.Title, query) ? 20 : 0;
        foreach (var term in terms)
            score += Contains(page.Title, term) ? 8 : Contains(page.Description, term) ? 4 : Contains(page.Body, term) ? 1 : 0;
        return score;
    }

    private static bool Contains(string text, string term) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
    private static string Escape(string text) =>
        Regex.Replace(System.Net.WebUtility.HtmlEncode(text), @"[\\\[\]*_`]", @"\$0");

    private static ContentResult Markdown(int status, string body) =>
        new() { StatusCode = status, ContentType = "text/markdown; charset=utf-8", Content = body };
}
