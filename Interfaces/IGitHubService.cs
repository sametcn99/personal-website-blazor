using personal_website_blazor.Models;

namespace personal_website_blazor.Interfaces;

public sealed record ReadmeContent(string Markdown, string Html, DateTimeOffset AsOf);

public interface IGitHubService
{
    DateTimeOffset? RepositoriesAsOf { get; }
    DateTimeOffset? ProfileAsOf { get; }
    Task<List<GitHubRepository>> GetUserRepositoriesAsync(string username, int perPage = int.MaxValue);
    Task<GitHubProfile?> GetUserProfileAsync(string username);
    Task<ReadmeContent> GetReadmeAsync();
    Task<RepositoryInsights?> GetRepositoryInsightsAsync(string owner, string name, CancellationToken cancellationToken = default);
}
