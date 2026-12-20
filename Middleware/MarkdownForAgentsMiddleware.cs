using System.Text;
using personal_website_blazor.Utilities;
using personal_website_blazor.Interfaces;

namespace personal_website_blazor.Middleware;

public class MarkdownForAgentsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<MarkdownForAgentsMiddleware> _logger;

    public MarkdownForAgentsMiddleware(RequestDelegate next, ILogger<MarkdownForAgentsMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!ShouldConvertToMarkdown(context.Request))
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value ?? "/";

        var markdownService = context.RequestServices.GetRequiredService<IMarkdownForAgentsService>();
        var markdown = await markdownService.GetPageMarkdownAsync(path);

        if (markdown is null)
        {
            if (path.Equals("/readme.md", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/readme", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "60";
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsync("README temporarily unavailable.", context.RequestAborted);
                return;
            }
            if (path.StartsWith("/blog/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/project/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/gist/", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                context.Response.ContentType = "text/markdown; charset=utf-8";
                context.Response.Headers.Vary = "Accept";
                await context.Response.WriteAsync("Article not found.", context.RequestAborted);
                return;
            }
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/markdown; charset=utf-8";
        context.Response.Headers.Vary = "Accept";
        context.Response.Headers.CacheControl = "public, max-age=3600";

        markdown = AgentSearchDiscovery.AddFrontMatter(markdown);
        var tokenCount = await markdownService.EstimateTokenCountAsync(markdown);
        context.Response.Headers["x-markdown-tokens"] = tokenCount.ToString();

        var markdownBytes = Encoding.UTF8.GetBytes(markdown);
        context.Response.Headers.ContentLength = markdownBytes.Length;

        await context.Response.Body.WriteAsync(markdownBytes, context.RequestAborted);
    }

    private static bool ShouldConvertToMarkdown(HttpRequest request)
    {
        if (request.Method != HttpMethods.Get)
            return false;

        if (request.Path.Value?.EndsWith(".md", StringComparison.OrdinalIgnoreCase) == true)
            return true;

        var types = request.GetTypedHeaders().Accept;
        if (types is null) return false;
        double? Quality(string type) => types
            .Where(x => x.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase))
            .Select(x => (double?)(x.Quality ?? 1)).Max();

        var markdown = Quality("text/markdown") ?? 0;
        var html = Quality("text/html") ?? Quality("text/*") ?? Quality("*/*") ?? 0;
        return markdown > 0 && markdown >= html;
    }
}
