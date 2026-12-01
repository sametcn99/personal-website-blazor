using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using personal_website_blazor;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Middleware;
using personal_website_blazor.Models;
using personal_website_blazor.Services;
using personal_website_blazor.Utilities;

var builder = WebApplication.CreateBuilder(args);

// ── Localization ───────────────────────────────────────────────────────
var supportedUiCultures = new[] { "en", "tr" };

// ── Configuration ──────────────────────────────────────────────────────
builder.Configuration.Sources.Clear();
builder.Configuration.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();

// ── Forwarded Headers ──────────────────────────────────────────────────
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// ── Data Protection ────────────────────────────────────────────────────
var keysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtectionBuilder = builder.Services.AddDataProtection()
    .SetApplicationName("personal-website-blazor")
    .SetDefaultKeyLifetime(TimeSpan.FromDays(90));

if (!string.IsNullOrEmpty(keysPath))
{
    Directory.CreateDirectory(keysPath);
    dataProtectionBuilder.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

// ── Options ────────────────────────────────────────────────────────────
builder.Services
    .AddOptions<GitHubOptions>()
    .Bind(builder.Configuration.GetSection(GitHubOptions.SectionName));

builder.Services
    .AddOptions<CachePolicyOptions>()
    .Bind(builder.Configuration.GetSection(CachePolicyOptions.SectionName));

// ── Services ───────────────────────────────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddSingleton<IStringLocalizer<SharedResources>, SharedStringLocalizer>();
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.SetDefaultCulture(supportedUiCultures[0])
        .AddSupportedCultures(supportedUiCultures)
        .AddSupportedUICultures(supportedUiCultures);
    options.ApplyCurrentCultureToResponseHeaders = true;
    // Profile URLs select their own language. Other pages respect the user's saved preference.
    options.RequestCultureProviders = new List<IRequestCultureProvider>
    {
        new CustomRequestCultureProvider(context => Task.FromResult(
            ProfileUrls.LanguageForPath(context.Request.Path.Value) is { } language
                ? new ProviderCultureResult(language)
                : null)),
        new CookieRequestCultureProvider(),
        new AcceptLanguageHeaderRequestCultureProvider(),
    };
});
builder.Services.AddSingleton<ISocialLinkProvider, SocialLinkProvider>();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(5);
        options.DisconnectedCircuitMaxRetained = 100;
        options.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(30);
    });

builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(options =>
{
    options.MaximumReceiveMessageSize = 512 * 1024;
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.HandshakeTimeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddScoped<IContentService, ContentService>();
builder.Services.AddScoped<IRssFeedService, RssFeedService>();
builder.Services.AddScoped<ISitemapService, SitemapService>();
builder.Services.AddScoped<IGitHubService, GitHubService>();
builder.Services.AddScoped<IProjectMetricsService, ProjectMetricsService>();
builder.Services.AddScoped<IMarkdownForAgentsService, MarkdownForAgentsService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<IMcpQueryService, McpQueryService>();

builder.Services.AddHttpClient(
    "GitHub", client =>
    {
        client.DefaultRequestHeaders.Add("User-Agent", "personal-website-blazor");
        client.DefaultRequestHeaders.Add("Accept", "application/vnd.github.v3+json");
    });

builder.Services.AddHttpClient(
    "project-metrics", client =>
    {
        client.DefaultRequestHeaders.Add("User-Agent", "personal-website-blazor");
        client.Timeout = TimeSpan.FromSeconds(10);
    });

// ── Build ──────────────────────────────────────────────────────────────
var app = builder.Build();

// ── Exception Handling ─────────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
else
{
    app.UseDeveloperExceptionPage();
}

// ── Pipeline ───────────────────────────────────────────────────────────
app.UseForwardedHeaders();
app.UseRequestLocalization();

// ── Global Exception Logger ─────────────────────────────────────────────
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        var logger = context.RequestServices.GetService<ILogger<Program>>();
        logger?.LogError(ex, "Unhandled exception on {Path}", context.Request.Path);
        throw;
    }
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// ── Security Headers ───────────────────────────────────────────────────
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; "
        + "script-src 'self' 'unsafe-inline' cdnjs.cloudflare.com https://cdn.jsdelivr.net https://static.cloudflareinsights.com; "
        + "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com cdnjs.cloudflare.com; "
        + "img-src 'self' data: https:; "
        + "font-src 'self' https://fonts.gstatic.com data:; "
        + "connect-src 'self' wss: ws: https://umami.sametcc.me https://cdn.jsdelivr.net https://cloudflareinsights.com; "
        + "frame-ancestors 'none'; "
        + "base-uri 'self'; "
        + "form-action 'self'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

    await next();
});

// ── Link Headers (RFC 8288 / RFC 9727) ────────────────────────────────
app.Use(async (context, next) =>
{
    if (IsAgentDiscoverablePage(context.Request.Path))
    {
        context.Response.OnStarting(() =>
        {
            if (context.Response.StatusCode == StatusCodes.Status200OK)
            {
                var path = context.Request.Path.Value ?? "/";
                var markdownPath = path == "/"
                    ? "/index.md"
                    : $"{path.TrimEnd('/')}.md";
                var links = new List<string>
                {
                    $"<{markdownPath}>; rel=\"alternate\"; type=\"text/markdown\"",
                    "</llms.txt>; rel=\"describedby\"",
                    "</openapi.json>; rel=\"describedby\"",
                };

                if (path == "/")
                {
                    links.Insert(2, "</.well-known/ai-catalog.json>; rel=\"ai-catalog\"; type=\"application/json\"");
                    links.Insert(2, "</.well-known/api-catalog>; rel=\"api-catalog\"");
                }

                var existing = context.Response.Headers.Link.ToString();
                context.Response.Headers.Link = string.IsNullOrWhiteSpace(existing)
                    ? string.Join(", ", links)
                    : $"{existing}, {string.Join(", ", links)}";
            }
            return Task.CompletedTask;
        });
    }

    await next();
});

// ── Rate Limiting (API) ────────────────────────────────────────────────
var rateLimitStore = new ConcurrentDictionary<string, RateLimitEntry>(StringComparer.OrdinalIgnoreCase);

app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/api")
        && !context.Request.Path.StartsWithSegments("/mcp"))
    {
        await next();
        return;
    }

    var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var entry = rateLimitStore.GetOrAdd(ip, _ => new RateLimitEntry());
    var windowStart = now / 60 * 60;

    lock (entry)
    {
        if (entry.WindowStart != windowStart)
        {
            entry.WindowStart = windowStart;
            entry.Count = 0;
        }

        entry.Count++;

        if (entry.Count > 120)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            return;
        }
    }

    await next();
});

// ── Cache Policy ───────────────────────────────────────────────────────
var cacheOptions = app.Services.GetRequiredService<IOptions<CachePolicyOptions>>().Value;

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var path = context.Request.Path;

        if (path.StartsWithSegments("/_blazor"))
        {
            context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers.Expires = "0";
            return Task.CompletedTask;
        }

        if (path.Equals("/rss.xml", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/sitemap.xml", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/feed.json", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/.well-known/ai-catalog.json", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/llms.txt", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/llms-full.txt", StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        if (context.Response.StatusCode == StatusCodes.Status200OK
            && Path.HasExtension(path))
        {
            var ext = Path.GetExtension(path.Value);
            if (ext is not null && IsStaticExtension(ext))
            {
                context.Response.Headers.CacheControl =
                    $"public, max-age={cacheOptions.StaticAssetsMaxAgeSeconds}";
                context.Response.Headers.Pragma = string.Empty;
                context.Response.Headers.Expires = string.Empty;
            }
        }

        return Task.CompletedTask;
    });

    await next();
});

// ── Antiforgery ────────────────────────────────────────────────────────
app.UseAntiforgery();

// ── Markdown for Agents ───────────────────────────────────────────────
app.UseMiddleware<MarkdownForAgentsMiddleware>();

// ── Umami Analytics Proxy ──────────────────────────────────────────────
// Proxies the Umami tracking script through the same origin to avoid
// Edge's Tracking Prevention blocking localStorage access.
app.Map("/umami/script.js", async (HttpContext context, IHttpClientFactory httpClientFactory) =>
{
    var client = httpClientFactory.CreateClient();
    client.Timeout = TimeSpan.FromSeconds(10);
    var response = await client.GetAsync("https://umami.sametcc.me/script.js");
    context.Response.StatusCode = (int)response.StatusCode;
    context.Response.ContentType = "application/javascript";
    context.Response.Headers.CacheControl = "public, max-age=3600";
    await response.Content.CopyToAsync(context.Response.Body);
});

// ── Controllers ────────────────────────────────────────────────────────
app.MapControllers();

// ── Container Health ───────────────────────────────────────────────────
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// ── UI Language Switch ──────────────────────────────────────────────────
// Blazor Server negotiates its culture once when the SignalR circuit starts,
// so switching the UI language requires setting the cookie and doing a full
// navigation rather than an in-place interactive update.
app.MapGet("/set-language/{culture}", SetLanguage);
app.MapPost("/set-language", ([FromForm] string culture, [FromForm] string? returnUrl, HttpContext context) =>
    SetLanguage(culture, returnUrl, context));

IResult SetLanguage(string culture, string? returnUrl, HttpContext context)
{
    var targetCulture = supportedUiCultures.FirstOrDefault(
        supported => string.Equals(supported, culture, StringComparison.OrdinalIgnoreCase)) ?? supportedUiCultures[0];

    context.Response.Cookies.Append(
        CookieRequestCultureProvider.DefaultCookieName,
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(targetCulture)),
        new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
        });

    context.Response.Headers.CacheControl = "no-store";
    var target = IsSafeLocalReturnUrl(returnUrl) ? returnUrl! : "/";
    var suffixIndex = target.IndexOfAny(['?', '#']);
    var path = suffixIndex < 0 ? target : target[..suffixIndex];
    if (ProfileUrls.LanguageForPath(path) is not null)
    {
        var suffix = suffixIndex < 0 ? string.Empty : target[suffixIndex..];
        target = ProfileUrls.ForLanguage(targetCulture) + suffix;
    }

    return Results.LocalRedirect(target);
}

// ── Razor Components ──────────────────────────────────────────────────
app.MapStaticAssets();
app.MapRazorComponents<personal_website_blazor.Components.App>()
    .AddInteractiveServerRenderMode();

app.Run();

// ── Helpers ───────────────────────────────────────────────────────────
static bool IsAgentDiscoverablePage(PathString path)
{
    var value = path.Value ?? "/";
    if (value == "/" || value.Contains('.', StringComparison.Ordinal))
        return value == "/";

    return value.Equals("/blog", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/blog/", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/gist", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/gist/", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/project", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/project/", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/content", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/repo", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/cv", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/readme", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/about", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/profile", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/timeline", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/skills", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/privacy-policy", StringComparison.OrdinalIgnoreCase)
        || value.Equals("/support", StringComparison.OrdinalIgnoreCase);
}

static bool IsSafeLocalReturnUrl(string? url) =>
    !string.IsNullOrWhiteSpace(url)
    && url.StartsWith('/')
    && !url.StartsWith("//", StringComparison.Ordinal)
    && !url.StartsWith("/\\", StringComparison.Ordinal)
    && !url.Any(char.IsControl);

static bool IsStaticExtension(string ext)
    => ext.Equals(".css", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".mjs", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".map", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".woff", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".woff2", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".ttf", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".eot", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".otf", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
    || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
