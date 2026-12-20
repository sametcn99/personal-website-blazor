using System.Globalization;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using personal_website_blazor.Interfaces;
using personal_website_blazor.Models;
using personal_website_blazor.Utilities;
using YamlDotNet.Serialization;

namespace personal_website_blazor.Services;

// One immutable publication per process. Deployment replaces the entire snapshot.
public sealed class ContentService : IContentService
{
    private static readonly string[] Sections = ["posts", "gists", "projects"];
    private static readonly Regex ValidSlug = new(@"\A[a-z0-9_-]+\z", RegexOptions.CultureInvariant);
    private readonly Dictionary<(string Section, string Slug), PostModel> _posts = new();
    private readonly Dictionary<(string Section, string Slug), string> _markdown = new();
    private readonly Dictionary<string, PostModel[]> _sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly ContentMetadata[] _metadata;
    public bool IsReady { get; }
    public int Count => _posts.Count;
    public int Excluded { get; }

    public ContentService(IWebHostEnvironment env, ILogger<ContentService> logger)
    {
        var yaml = new DeserializerBuilder().WithDuplicateKeyChecking().Build();
        var errors = 0;
        foreach (var section in Sections)
        {
            var folder = Path.Combine(env.ContentRootPath, "content", section);
            if (!Directory.Exists(folder))
            {
                logger.LogError("Missing content section {Section}", section);
                errors++;
                continue;
            }

            var files = Directory.EnumerateFiles(folder)
                .Where(path => Path.GetExtension(path) is ".mdx" or ".md")
                .GroupBy(Path.GetFileNameWithoutExtension);
            foreach (var group in files)
            {
                var slug = group.Key!;
                try
                {
                    if (!ValidSlug.IsMatch(slug) || group.Count() != 1)
                        throw new InvalidDataException("Invalid or duplicate content slug.");
                    var raw = File.ReadAllText(group.Single());
                    var post = Parse(section, slug, raw, yaml);
                    if (post is null)
                    {
                        Excluded++;
                        continue;
                    }
                    _posts.Add((section, slug), post);
                    _markdown.Add((section, slug), raw);
                }
                catch (Exception ex)
                {
                    // YAML diagnostics may include unpublished text. Log only the file and error type.
                    logger.LogError("Rejected {Section}/{Slug} ({Reason})", section, slug, ex.GetType().Name);
                    errors++;
                }
            }

            _sections[section] = _posts.Values.Where(x => x.Section == section)
                .OrderByDescending(x => x.PublishDate).ThenBy(x => x.Slug, StringComparer.Ordinal).ToArray();
        }

        _metadata = _posts.Values.Select(ToMetadata)
            .OrderByDescending(x => x.UpdatedAt ?? x.PublishedAt, StringComparer.Ordinal)
            .ThenBy(x => x.Href, StringComparer.Ordinal).ToArray();
        IsReady = errors == 0 && _posts.Count > 0 && _sections.Values.All(x => x.Length > 0);
        logger.LogInformation("Content index built with {Count} published, {Excluded} excluded and {Errors} invalid", Count, Excluded, errors);
    }

    private static PostModel? Parse(string section, string slug, string raw, IDeserializer yaml)
    {
        var document = Markdown.Parse(raw, PublishedHtml.Pipeline);
        if (document.FirstOrDefault() is not YamlFrontMatterBlock block)
            throw new InvalidDataException("Missing front matter.");
        var fields = yaml.Deserialize<Dictionary<string, object>>(block.Lines.ToString())
            ?? throw new InvalidDataException("Empty metadata.");
        string? Field(string key) => fields.GetValueOrDefault(key)?.ToString()?.Trim();
        string[] List(string key) => ReadStringArray(fields.GetValueOrDefault(key));
        DateTime? Date(string key) => Field(key) is { Length: > 0 } value
            ? DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : null;

        if (string.IsNullOrWhiteSpace(Field("status")))
            throw new InvalidDataException("Explicit publication status required.");
        if (!string.Equals(Field("status"), "published", StringComparison.OrdinalIgnoreCase))
            return null;
        if (string.IsNullOrWhiteSpace(Field("title")))
            throw new InvalidDataException("Missing title.");

        var html = PublishedHtml.Clean(document.ToHtml(PublishedHtml.Pipeline));
        return new PostModel
        {
            Section = section, Slug = slug, Title = Field("title")!,
            Description = Field("summary") ?? Field("description") ?? "",
            PublishDate = Date("publishedAt") ?? Date("publishDate"), UpdatedAt = Date("updatedAt"),
            Image = Field("image"), Author = Field("author"), Tags = List("tags"),
            Topics = List("topics"), Technologies = List("technologies"),
            RelatedPosts = List("relatedPosts"), RelatedProjects = List("relatedProjects"),
            CanonicalUrl = Field("canonicalUrl"), ContentType = Field("type") ?? "",
            Status = "published", ProjectStatus = Field("projectStatus"),
            Repo = Field("repo"), NpmPackage = Field("npm"),
            Language = Field("language") is { Length: > 0 } language ? language :
                (Regex.IsMatch(raw, "[çğıöşüÇĞİÖŞÜ]") ? "tr" : "en"),
            Content = html, SearchableText = HtmlUtility.StripHtml(html),
            TocItems = HtmlUtility.ExtractHeadings(html).ToArray()
        };
    }

    // Lists and components may mutate their own models. Never expose snapshot arrays.
    private static PostModel Copy(PostModel post, bool metadataOnly = false) => post with
    {
        Tags = [.. post.Tags], Technologies = [.. post.Technologies], Topics = [.. post.Topics],
        RelatedProjects = [.. post.RelatedProjects], RelatedPosts = [.. post.RelatedPosts],
        Content = metadataOnly ? "" : post.Content,
        TocItems = metadataOnly ? [] : post.TocItems.Select(x => x with { }).ToArray()
    };

    public string? GetMarkdown(string section, string slug) =>
        _markdown.GetValueOrDefault((section.ToLowerInvariant(), slug));

    public Task<PostModel?> GetPostAsync(string section, string slug) =>
        Task.FromResult(_posts.TryGetValue((section.ToLowerInvariant(), slug), out var post) ? Copy(post) : null);

    public Task<List<PostModel>> GetPostsAsync(string section) =>
        Task.FromResult(_sections.GetValueOrDefault(section, []).Select(p => Copy(p)).ToList());

    public Task<List<PostModel>> GetPostMetadataListAsync(string section) =>
        Task.FromResult(_sections.GetValueOrDefault(section, []).Select(p => Copy(p, true)).ToList());

    public Task<List<ContentMetadata>> GetAllContentsAsync() =>
        Task.FromResult(_metadata.Select(p => p with
        {
            Tags = [.. p.Tags], Technologies = [.. p.Technologies], Topics = [.. p.Topics],
            RelatedProjects = [.. p.RelatedProjects], RelatedPosts = [.. p.RelatedPosts]
        }).ToList());

    private static ContentMetadata ToMetadata(PostModel p)
    {
        var urlPrefix = GetUrlPrefix(p.Section);
        return new ContentMetadata
        {
            Title = p.Title,
            Href = $"/{urlPrefix}/{p.Slug}",
            PublishedAt = p.PublishDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            UpdatedAt = p.UpdatedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Summary = p.Description ?? string.Empty,
            SearchableText = p.SearchableText,
            Tags = p.Tags,
            Technologies = p.Technologies,
            Topics = p.Topics,
            RelatedProjects = p.RelatedProjects,
            RelatedPosts = p.RelatedPosts,
            CanonicalUrl = p.CanonicalUrl,
            ContentType = p.ContentType,
            Status = p.Status,
            ProjectStatus = p.ProjectStatus,
            Repo = p.Repo,
            NpmPackage = p.NpmPackage,
            Language = p.Language,
        };

    }

    public Task<List<SearchResult>> SearchAsync(string query, string? section = null)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Task.FromResult(new List<SearchResult>());

        var allPosts = _posts.Values;
        var q = query.Trim();

        var sections = section is not null
            ? new[] { (section, GetUrlPrefix(section)) }
            : new[] { ("posts", "blog"), ("gists", "gist"), ("projects", "project") };

        var results = new List<SearchResult>();

        foreach (var (fsSection, urlPrefix) in sections)
        {
            var sectionPosts = allPosts.Where(p => p.Section == fsSection);

            foreach (var post in sectionPosts)
            {
                var matchTitle = post.Title.Contains(q, StringComparison.OrdinalIgnoreCase);
                var matchDesc = post.Description is not null && post.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
                var searchableMetadata = post.Tags
                    .Concat(post.Technologies)
                    .Concat(post.Topics);
                var matchTags = searchableMetadata.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase));
                var matchContent = post.SearchableText is not null && post.SearchableText.Contains(q, StringComparison.OrdinalIgnoreCase);

                if (!matchTitle && !matchDesc && !matchTags && !matchContent)
                    continue;

                var snippet = matchContent
                    ? HtmlUtility.GetSnippet(post.SearchableText, q)
                    : matchTags
                        ? $"Metadata: {string.Join(", ", searchableMetadata)}"
                        : post.Description;

                var typeLabel = urlPrefix switch
                {
                    "blog" => "Blog",
                    "gist" => "Gist",
                    "project" => "Project",
                    _ => "Article",
                };

                results.Add(new SearchResult
                {
                    Title = post.Title,
                    Summary = post.Description ?? string.Empty,
                    Href = $"/{urlPrefix}/{post.Slug}",
                    TypeLabel = typeLabel,
                    PublishedAt = post.PublishDate?.ToString("yyyy-MM-dd"),
                    UpdatedAt = post.UpdatedAt?.ToString("yyyy-MM-dd"),
                    MatchSnippet = snippet ?? string.Empty,
                    Tags = [.. post.Tags],
                });
            }
        }

        return Task.FromResult(results
            .OrderByDescending(r => r.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(r => r.MatchSnippet?.Length ?? 0)
            .ToList());
    }

    private static string GetUrlPrefix(string section) => section switch
    {
        "posts" => "blog",
        "gists" => "gist",
        "projects" => "project",
        _ => section,
    };

    private static string[] ReadStringArray(object? value) => value switch
    {
        List<object> list => list.Select(item => item.ToString() ?? string.Empty).Where(item => item.Length > 0).ToArray(),
        string text when !string.IsNullOrWhiteSpace(text) => new[] { text },
        _ => Array.Empty<string>(),
    };
}
