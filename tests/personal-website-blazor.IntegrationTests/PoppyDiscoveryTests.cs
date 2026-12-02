using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace personal_website_blazor.IntegrationTests;

public class PoppyDiscoveryTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("sametcc.me", "application/json")]
    [InlineData("www.sametcc.me", "text/markdown")]
    public async Task WellKnownPathReturnsWebsiteManifest(string host, string accept)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{host}/.well-known/poppy.json");
        request.Headers.Accept.ParseAdd(accept);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var manifest = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = manifest.RootElement;
        Assert.Equal("0.1", root.GetProperty("protocol_version").GetString());
        var organization = root.GetProperty("organization");
        Assert.Equal("Samet Can Cıncık", organization.GetProperty("name").GetString());
        Assert.Equal(host.Replace("www.", ""), organization.GetProperty("domain").GetString());
        Assert.Empty(root.GetProperty("web").EnumerateObject());
        Assert.False(root.TryGetProperty("auth", out _));
    }
}
