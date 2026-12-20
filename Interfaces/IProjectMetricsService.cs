using personal_website_blazor.Models;

namespace personal_website_blazor.Interfaces;

public interface IProjectMetricsService
{
    // In-memory only. The background worker owns refresh and source selection.
    ProjectMetrics? GetMetrics(string slug);
}
