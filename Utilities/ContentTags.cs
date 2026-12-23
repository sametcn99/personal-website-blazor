using personal_website_blazor.Models;

namespace personal_website_blazor.Utilities;

public static class ContentTags
{
    public static string ArchiveUrl(string tag) => $"/content?tag={Uri.EscapeDataString(tag)}";

    public static IEnumerable<string> Labels(PostModel post) =>
        post.Tags
            .Concat(post.Technologies)
            .Concat(post.Topics)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    public static bool Matches(PostModel post, string tag) =>
        Labels(post).Contains(tag, StringComparer.OrdinalIgnoreCase);

    // Keep the selected tag visible even when it normally falls outside the card preview.
    public static IEnumerable<string> Preview(PostModel post, string? selected, int limit)
    {
        var labels = Labels(post);
        if (!string.IsNullOrWhiteSpace(selected))
            labels = labels.OrderByDescending(label => label.Equals(selected, StringComparison.OrdinalIgnoreCase));

        return labels.Take(limit);
    }
}
