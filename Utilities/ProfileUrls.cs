namespace personal_website_blazor.Utilities;

internal static class ProfileUrls
{
    public const string SiteOrigin = "https://sametcc.me";
    public const string ContactEmail = "sametcn99@gmail.com";
    public const string ContactEmailUrl = "mailto:" + ContactEmail;
    public const string AuthorName = "Samet Can Cıncık";
    public const string AuthorAlternateName = "Samet Can Cincik";
    public const string PersonId = SiteOrigin + "/#samet-can-cincik";
    public const string EnglishPath = "/about";
    public const string TurkishPath = "/tr/about";

    public const string TurkishDocumentationArticle = "/blog/projeler-icin-ortak-developer-ve-ai-dokumantasyonu";
    public const string EnglishAiArticle = "/blog/hype-driven-development";

    public static string ForLanguage(string language) =>
        string.Equals(language, "tr", StringComparison.OrdinalIgnoreCase) ? TurkishPath : EnglishPath;

    public static string? LanguageForPath(string? path) => path?.TrimEnd('/').ToLowerInvariant() switch
    {
        EnglishPath => "en",
        TurkishPath => "tr",
        _ => null,
    };

    public static bool IsSiteAuthor(string? name) =>
        string.IsNullOrWhiteSpace(name)
        || string.Equals(name.Trim(), AuthorName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name.Trim(), AuthorAlternateName, StringComparison.OrdinalIgnoreCase);
}
