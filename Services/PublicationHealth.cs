using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace personal_website_blazor.Services;

public sealed class PublicationHealth(ContentService content, IWebHostEnvironment env) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!content.IsReady)
            return HealthCheckResult.Unhealthy("Content index incomplete");
        foreach (var path in new[] { "dist/css/app.min.css", "dist/js/app-bootstrap.min.js", "dist/js/dom.min.js", "dist/js/content-scripts.min.js",
            "dist/js/highlight.min.js", "dist/js/syntax.min.css", "dist/js/editor.min.js", "dist/js/editor.min.css",
            "_framework/blazor.web.js", "dist/js/worker.min.js", "dist/js/diagram.min.js", "dist/js/chunks/diagram-flowchart.mjs" })
            if (env.WebRootFileProvider.GetFileInfo(path) is not { Exists: true, Length: > 0 })
                return HealthCheckResult.Unhealthy("Missing web asset");

        foreach (var name in new[] { "profile.json", "profile.tr.json" })
        {
            await using var stream = File.OpenRead(Path.Combine(env.ContentRootPath, "content", name));
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var profile = document.RootElement;
            if (!profile.TryGetProperty("jobTitle", out var job) || string.IsNullOrWhiteSpace(job.GetString())
                || !profile.TryGetProperty("summary", out var summary) || string.IsNullOrWhiteSpace(summary.GetString())
                || (name == "profile.json" && (!profile.TryGetProperty("name", out var author)
                    || string.IsNullOrWhiteSpace(author.GetString()))))
                return HealthCheckResult.Unhealthy("Invalid profile");
        }
        return HealthCheckResult.Healthy();
    }
}
