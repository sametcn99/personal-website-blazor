using Ganss.Xss;
using Markdig;

namespace personal_website_blazor.Utilities;

internal static class PublishedHtml
{
    internal static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseYamlFrontMatter().UseAdvancedExtensions().Build();
    private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith(("a abbr article b blockquote br caption code dd del details div dl dt em " +
            "figcaption figure h1 h2 h3 h4 h5 h6 hr i img ins kbd li mark ol p pre s samp section small span " +
            "strong sub summary sup table tbody td tfoot th thead tr u ul var").Split(' '));
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.UnionWith("alt class colspan height href id open rowspan src start title width".Split(' '));
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.UnionWith(["https", "http", "mailto", "tel"]);
        return sanitizer;
    }

    internal static string Clean(string html) => Sanitizer.Sanitize(html);
    internal static string Render(string markdown) => Clean(Markdown.ToHtml(markdown, Pipeline));
}
