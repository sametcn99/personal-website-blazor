using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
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
// Trust the last hop only. Host is validated separately and is never forwarded.
var proxies = new List<IPAddress>();
foreach (var host in (builder.Configuration["TrustedProxies"] ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
{
    if (IPAddress.TryParse(host, out var address))
        proxies.Add(address);
    else
    {
        try { proxies.AddRange(await Dns.GetHostAddressesAsync(host).WaitAsync(TimeSpan.FromSeconds(3))); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or TimeoutException)
        {
            Console.Error.WriteLine("Configured proxy could not be resolved. Forwarded headers from unknown addresses are ignored.");
        }
    }
}
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var proxy in proxies) options.KnownProxies.Add(proxy);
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

builder.Services.AddHttpClient("OutlinePublic", client =>
{
    client.BaseAddress = new Uri("https://outline.sametcc.me/api/");
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("sametcc.me/1.0");
    client.DefaultRequestHeaders.Add("X-API-Version", "2");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
builder.Services.AddHttpClient("PublicMedia", client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("sametcc.me/1.0");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
builder.Services.AddSingleton<MediaDetailsCache>();
builder.Services.AddSingleton<MediaDetailsService>();
builder.Services.AddSingleton<ActivityService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ActivityService>());
builder.Services.AddSingleton<ContentService>();
builder.Services.AddSingleton<IContentService>(sp => sp.GetRequiredService<ContentService>());
builder.Services.AddScoped<IRssFeedService, RssFeedService>();
builder.Services.AddScoped<ISitemapService, SitemapService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGitHubService, GitHubService>();
builder.Services.AddSingleton<ProjectMetricsService>();
builder.Services.AddSingleton<IProjectMetricsService>(sp => sp.GetRequiredService<ProjectMetricsService>());
if (builder.Configuration.GetValue("GitHub:RefreshMetrics", builder.Environment.IsProduction()))
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ProjectMetricsService>());
builder.Services.AddScoped<IMarkdownForAgentsService, MarkdownForAgentsService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<IMcpQueryService, McpQueryService>();

builder.Services.AddHttpClient(
    "GitHub", (sp, client) =>
    {
        client.DefaultRequestHeaders.Add("User-Agent", "personal-website-blazor");
        client.BaseAddress = new Uri("https://api.github.com/");
        client.Timeout = TimeSpan.FromSeconds(6);
        client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
        var token = sp.GetRequiredService<IOptions<GitHubOptions>>().Value.Token;
        if (!string.IsNullOrWhiteSpace(token))
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
    });

builder.Services.AddHttpClient(
    "project-metrics", client =>
    {
        client.DefaultRequestHeaders.Add("User-Agent", "personal-website-blazor");
        client.Timeout = TimeSpan.FromSeconds(10);
    });

builder.Services.AddHttpClient("Readme", client =>
{
    client.Timeout = TimeSpan.FromSeconds(6);
    client.MaxResponseContentBufferSize = 512 * 1024;
});
builder.Services.AddSingleton<SiteMetrics>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler>(
    sp => sp.GetRequiredService<SiteMetrics>());
builder.Services.AddHealthChecks().AddCheck<PublicationHealth>("publication");
builder.Services.AddRateLimiter(options =>
{
    // The framework reclaims idle partitions. The shared concurrency limiter
    // also bounds CPU-intensive endpoints independent of client identity.
    options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            IsMetered(ctx.Request.Path)
                ? RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("unmetered")),
        PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            IsExpensive(ctx.Request.Path)
                ? RateLimitPartition.GetConcurrencyLimiter("render",
                    _ => new ConcurrencyLimiterOptions { PermitLimit = 6, QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("ordinary")));
    options.OnRejected = (context, _) =>
    {
        var response = context.HttpContext.Response;
        context.HttpContext.RequestServices.GetRequiredService<SiteMetrics>().RequestRejected();
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.RetryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
            ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString() : "2";
        return ValueTask.CompletedTask;
    };
});

// ── Build ──────────────────────────────────────────────────────────────
var app = builder.Build();
var publication = app.Services.GetRequiredService<ContentService>();
if (args.Contains("--validate-content"))
{
    var health = await app.Services.GetRequiredService<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService>()
        .CheckHealthAsync();
    if (health.Status != Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy || publication.Excluded != 0)
        throw new InvalidDataException("Refusing to publish invalid or unpublished articles.");
    return;
}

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
app.UseRateLimiter();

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
        + "script-src 'self' https://static.cloudflareinsights.com; "
        + "object-src 'none'; worker-src 'self'; "
        + "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; "
        + "img-src 'self' data: https:; "
        + "font-src 'self' https://fonts.gstatic.com data:; "
        + $"connect-src 'self' wss://sametcc.me wss://www.sametcc.me {(context.Request.IsHttps ? "wss" : "ws")}://{context.Request.Host} https://umami.sametcc.me https://cloudflareinsights.com; "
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

        if (context.Response.StatusCode == StatusCodes.Status200OK && Path.HasExtension(path)
            && IsStaticExtension(Path.GetExtension(path.Value)!))
        {
            var headers = context.Response.Headers;
            // MapStaticAssets already supplies immutable for content-addressed files.
            if (path.StartsWithSegments("/dist") && !headers.CacheControl.ToString().Contains("immutable"))
                headers.CacheControl = "public, max-age=0, must-revalidate";
            else if (!headers.ContainsKey("Cache-Control"))
                headers.CacheControl = $"public, max-age={cacheOptions.StaticAssetsMaxAgeSeconds}";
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
    using var response = await client.GetAsync("https://umami.sametcc.me/script.js", context.RequestAborted);
    context.Response.StatusCode = (int)response.StatusCode;
    context.Response.ContentType = "application/javascript";
    context.Response.Headers.CacheControl = "public, max-age=3600";
    await response.Content.CopyToAsync(context.Response.Body);
});

// ── Controllers ────────────────────────────────────────────────────────
app.MapControllers();

// ── Container Health ───────────────────────────────────────────────────
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapHealthChecks("/health/ready");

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
static bool IsExpensive(PathString path) =>
    path.StartsWithSegments("/.well-known/search") || path.StartsWithSegments("/llms-full.txt")
    || path.StartsWithSegments("/opengraph-image") || path.StartsWithSegments("/mcp") || path.StartsWithSegments("/api/content/search");

static bool IsMetered(PathString path) => path.StartsWithSegments("/api") || IsExpensive(path);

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
        || value.Equals("/contact", StringComparison.OrdinalIgnoreCase)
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
