using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class ApiTokenAuthenticationTests : IDisposable
{
    private const string TokenProject = "api/dabbler/project";

    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task AToken_SignsInAsItsOwnProject_InItsOwnOrganization()
    {
        var tokenA = await IssueAsync(TrackerApiFactory.Pm, _api.ProjectA);
        var tokenB = await IssueAsync(TrackerApiFactory.PmInB, _api.ProjectB);

        Assert.Equal(new TokenProjectDto(_api.ProjectA.Id, "Project A"), await ProjectOfAsync(tokenA));
        Assert.Equal(new TokenProjectDto(_api.ProjectB.Id, "Project B"), await ProjectOfAsync(tokenB));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer")]
    [InlineData("Bearer unknown")]
    [InlineData("Basic {0}")]
    [InlineData("{0}")]
    [InlineData("Bearer {0}x")]
    public async Task WithoutAValidToken_Is401(string? authorization)
    {
        var token = await IssueAsync(TrackerApiFactory.Pm, _api.ProjectA);
        using var client = _api.CreateClient();
        if (authorization is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Authorization", string.Format(authorization, token));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(TokenProject)).StatusCode);
    }

    [Fact]
    public async Task ARevokedToken_Is401_FromTheNextRequestOn()
    {
        var token = await IssueAsync(TrackerApiFactory.Pm, _api.ProjectA);
        using var client = ClientWith(token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(TokenProject)).StatusCode);
        var id = _api.Business(db => db.ApiTokens.IgnoreQueryFilters().Single().Id);

        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        (await pm.PostAsync($"{TokensOf(_api.ProjectA)}/{id}/revoke", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(TokenProject)).StatusCode);
    }

    [Fact]
    public async Task AToken_OpensNoAddressForPeople()
    {
        using var client = ClientWith(await IssueAsync(TrackerApiFactory.Pm, _api.ProjectA));

        foreach (var url in new[] { "api/me", "api/projects", TokensOf(_api.ProjectA), "api/dabblers" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task APerson_OpensNoAddressForTokens_AndChangesNothingAboutAToken()
    {
        var token = await IssueAsync(TrackerApiFactory.Pm, _api.ProjectA);
        using var person = _api.CreateClientFor(TrackerApiFactory.PmInB);

        Assert.Equal(HttpStatusCode.Unauthorized, (await person.GetAsync(TokenProject)).StatusCode);

        person.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(
            _api.ProjectA.Id, (await person.GetFromJsonAsync<TokenProjectDto>(TokenProject))!.ProjectId);
    }

    private static string TokensOf(Project project) => $"api/projects/{project.Id}/api-tokens";

    private async Task<string> IssueAsync(int pmUserId, Project project)
    {
        using var pm = _api.CreateClientFor(pmUserId);
        var response = await pm.PostAsJsonAsync(TokensOf(project), new IssueApiTokenRequest("dabbler"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token;
    }

    private HttpClient ClientWith(string token)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task<TokenProjectDto?> ProjectOfAsync(string token)
    {
        using var client = ClientWith(token);
        return await client.GetFromJsonAsync<TokenProjectDto>(TokenProject);
    }
}
