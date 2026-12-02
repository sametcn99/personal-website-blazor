namespace personal_website_blazor.Utilities;

internal static class AgentSearchDiscovery
{
    public const string Endpoint = ProfileUrls.SiteOrigin + "/.well-known/search?q={query}";
    public const string Instructions = "Search this site by keyword or question. URL-encode the query and use the Markdown results to find relevant pages.";
    public const string Method = "GET";
    public const string Documentation = "https://developers.cloudflare.com/ai-search/how-to/search-for-agents/";

    public static string AddFrontMatter(string markdown)
    {
        var fields = $"""
            agent:
              instructions: "{Instructions}"
              endpoint: "{Endpoint}"
              method: "{Method}"
              documentation: "{Documentation}"
            """;
        markdown = markdown.TrimStart('\uFEFF');
        var hasHeader = markdown.StartsWith("---\n", StringComparison.Ordinal) ||
                        markdown.StartsWith("---\r\n", StringComparison.Ordinal);
        return hasHeader
            ? "---\n" + fields + markdown[3..]
            : "---\n" + fields + "\n---\n\n" + markdown;
    }
}
