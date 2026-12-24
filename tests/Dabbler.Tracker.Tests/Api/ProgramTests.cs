using System.Net;
using Dabbler.Tracker.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// The Api's pipeline, hosted in memory. Web and Api both declare a global
/// <c>Program</c>, so the factory finds the Api's entry point through
/// <see cref="CurrentUser"/>, a type of the Api's own.
/// </summary>
public sealed class ProgramTests(WebApplicationFactory<CurrentUser> factory)
    : IClassFixture<WebApplicationFactory<CurrentUser>>
{
    [Fact]
    public async Task Me_WithoutInternalApiKey_Is401()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_WithoutInternalApiKey_Is200()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/_health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
