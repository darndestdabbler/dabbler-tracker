using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Dabbler.Tracker.Api.ApiTokens;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class ApiTokenServiceTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string TokensA => $"api/projects/{_api.ProjectA.Id}/api-tokens";

    private string TokensB => $"api/projects/{_api.ProjectB.Id}/api-tokens";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task IssueAsync_StoresOnlyTheHash_ForTheProjectAndItsOrganization()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);

        var token = await IssueAsync(pm, "  dabbler on the build server ");

        Assert.Equal(43, token.Length); // 32 random bytes
        var stored = Assert.Single(Stored());
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(token)), stored.TokenHash);
        Assert.Equal("dabbler on the build server", stored.Name);
        Assert.Equal(
            (TrackerApiFactory.OrganizationA, _api.ProjectA.Id, TrackerApiFactory.Pm),
            (stored.OrganizationId, stored.ProjectId, stored.IssuedByUserId));
        Assert.Null(stored.RevokedAtUtc);
        Assert.NotEqual(token, await IssueAsync(pm, "Another"));
    }

    [Fact]
    public async Task ListAsync_HasTheProjectsOwnTokens_LatestFirst_WithoutTheirText()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        var token = await IssueAsync(pm, "First");
        await IssueAsync(pm, "Second");
        await IssueAsync(pmInB, "In B", TokensB);

        var tokens = await pm.GetFromJsonAsync<List<ApiTokenDto>>(TokensA);

        Assert.Equal(["Second", "First"], tokens!.Select(t => t.Name));
        Assert.DoesNotContain(token, await pm.GetStringAsync(TokensA));
    }

    [Fact]
    public async Task RevokeAsync_KeepsWhoRevokedItFirst_AndLeavesTheOthersWorking()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var revoked = await IssueAsync(pm, "Old");
        var other = await IssueAsync(pm, "New");
        var id = Stored().Single(t => t.Name == "Old").Id;

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(pm, TokensA, id)).StatusCode);
        var first = Stored().Single(t => t.Id == id);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(pm, TokensA, id)).StatusCode);

        Assert.NotNull(first.RevokedAtUtc);
        Assert.Equal(TrackerApiFactory.Pm, first.RevokedByUserId);
        Assert.Equal(first.RevokedAtUtc, Stored().Single(t => t.Id == id).RevokedAtUtc);
        Assert.Null(await FindAsync(revoked));
        Assert.Equal("New", (await FindAsync(other))?.Name);
        var listed = await pm.GetFromJsonAsync<List<ApiTokenDto>>(TokensA);
        Assert.Equal([false, true], listed!.Select(t => t.RevokedAtUtc is not null));
    }

    [Fact]
    public async Task RevokeAsync_OfAnotherProjectsToken_Is404_AndTheTokenKeepsWorking()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        var token = await IssueAsync(pmInB, "In B", TokensB);
        var id = Assert.Single(Stored()).Id;

        Assert.Equal(HttpStatusCode.NotFound, (await RevokeAsync(pm, TokensA, id)).StatusCode);

        Assert.NotNull(await FindAsync(token));
    }

    [Fact]
    public async Task FindActiveAsync_FindsATokenByItsExactText_WithNobodySignedIn()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var token = await IssueAsync(pm, "dabbler");

        Assert.Equal(_api.ProjectA.Id, (await FindAsync(token))?.ProjectId);
        Assert.Null(await FindAsync(token[1..]));
        Assert.Null(await FindAsync(""));
    }

    [Theory]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    public async Task AnyoneButAPmOfTheProject_IsRefused(int userId, HttpStatusCode expected)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        await IssueAsync(pm, "dabbler");
        var id = Assert.Single(Stored()).Id;
        using var client = _api.CreateClientFor(userId);

        Assert.Equal(expected, (await client.GetAsync(TokensA)).StatusCode);
        Assert.Equal(
            expected, (await client.PostAsJsonAsync(TokensA, new IssueApiTokenRequest("Mine"))).StatusCode);
        Assert.Equal(expected, (await RevokeAsync(client, TokensA, id)).StatusCode);

        Assert.Null(Assert.Single(Stored()).RevokedAtUtc);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task ANameThatIsMissingOrTooLong_IsRefused(string? name)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await pm.PostAsJsonAsync(
            TokensA, new IssueApiTokenRequest(name ?? new string('x', ApiToken.MaxNameLength + 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Stored());
    }

    private async Task<string> IssueAsync(HttpClient client, string name, string? url = null)
    {
        var response = await client.PostAsJsonAsync(url ?? TokensA, new IssueApiTokenRequest(name));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token;
    }

    private static Task<HttpResponseMessage> RevokeAsync(HttpClient client, string tokens, int id) =>
        client.PostAsync($"{tokens}/{id}/revoke", content: null);

    private List<ApiToken> Stored() =>
        _api.Business(db => db.ApiTokens.IgnoreQueryFilters().AsNoTracking().ToList());

    private async Task<ApiToken?> FindAsync(string token)
    {
        using var scope = _api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApiTokenService>()
            .FindActiveAsync(token, CancellationToken.None);
    }
}
