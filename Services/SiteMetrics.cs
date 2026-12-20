using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Components.Server.Circuits;
using personal_website_blazor.Interfaces;

namespace personal_website_blazor.Services;

// Low-cardinality metrics only. Never tag an address, query or circuit ID.
public sealed class SiteMetrics : CircuitHandler
{
    private readonly Counter<long> _disconnects;
    private readonly Counter<long> _rejections;

    public SiteMetrics(IMeterFactory meters, IGitHubService github, ContentService content, TimeProvider clock)
    {
        var meter = meters.Create("PersonalWebsite");
        _disconnects = meter.CreateCounter<long>("site.circuit.disconnects");
        _rejections = meter.CreateCounter<long>("site.requests.rejected");
        meter.CreateObservableGauge("site.content.published", () => content.Count);
        meter.CreateObservableGauge("site.repositories.age", () =>
            github.RepositoriesAsOf is { } last ? (clock.GetUtcNow() - last).TotalSeconds : -1, "s");
    }

    public void RequestRejected() => _rejections.Add(1);

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _disconnects.Add(1);
        return Task.CompletedTask;
    }
}
