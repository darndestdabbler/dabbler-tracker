using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormLinksControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Redeem_WithTheInternalKeyAndNoUser_SaysWhomAndWhatItIsFor()
    {
        var (assignmentId, token) = await SendLinkAsync();
        using var client = SignedOutClient();

        var response = await RedeemAsync(client, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            new RedeemedFormLinkDto(
                assignmentId, TrackerApiFactory.OrganizationA, TrackerApiFactory.Developer, "developer@example.test"),
            await response.Content.ReadFromJsonAsync<RedeemedFormLinkDto>());
    }

    [Fact]
    public async Task Redeem_FromASessionAnotherLinkOpened_Works()
    {
        var (assignmentId, token) = await SendLinkAsync();
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        client.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, (assignmentId + 1).ToString());

        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(client, token)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a-wrong-key")]
    public async Task Redeem_WithoutTheInternalKey_Is401(string? key)
    {
        var (_, token) = await SendLinkAsync();
        using var client = _api.CreateClient();
        if (key is not null)
        {
            client.DefaultRequestHeaders.Add("X-Internal-Api-Key", key);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await RedeemAsync(client, token)).StatusCode);
    }

    [Fact]
    public async Task TheInternalKeyWithNoUser_OpensNothingElse()
    {
        using var client = SignedOutClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/projects")).StatusCode);
    }

    [Fact]
    public async Task Redeem_AnUnknownToken_Is404_AndSaysWhy()
    {
        using var client = SignedOutClient();

        var response = await RedeemAsync(client, "not-a-token");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("not valid, or has expired", problem!.Detail);
    }

    [Fact]
    public async Task Redeem_TooOften_Is429()
    {
        var (_, token) = await SendLinkAsync();
        using var client = SignedOutClient();
        for (var i = 0; i < FormLinkService.RedemptionsPerWindow; i++)
        {
            await RedeemAsync(client, token);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await RedeemAsync(client, token)).StatusCode);
    }

    [Fact]
    public async Task RequestOwn_IsAcceptedForAnyone_AndRefusedWithoutALink()
    {
        var (_, token) = await SendLinkAsync();
        using var client = SignedOutClient();

        Assert.Equal(HttpStatusCode.NoContent, (await RequestOwnAsync(client, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RequestOwnAsync(client, "not-a-token")).StatusCode);
    }

    [Fact]
    public async Task RequestOwn_InAnArchivedProject_IsRefused_UntilItIsRestored_ButRedeemWorks()
    {
        var (_, token) = await SendLinkAsync();
        using var client = SignedOutClient();

        await _api.AssertRefusedUntilRestoredAsync(
            () => RequestOwnAsync(client, token, "developer@example.test"), () => Assert.Single(_api.Mailer.Sent));
        Assert.Equal(2, _api.Mailer.Sent.Count);

        await _api.ArchiveProjectAAsync();
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(client, token)).StatusCode);
    }

    private async Task<(int AssignmentId, string Token)> SendLinkAsync()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        using var scope = _api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FormLinkService>().SendAsync(assignment, default);
        return (assignment.Id, _api.Mailer.LastToken);
    }

    private HttpClient SignedOutClient()
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            _api.Services.GetRequiredService<IConfiguration>()["DabblerSecurity:InternalApiKey"]);
        return client;
    }

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("api/form-links/redeem", new RedeemFormLinkRequest(token));

    private static Task<HttpResponseMessage> RequestOwnAsync(
        HttpClient client, string token, string email = "nobody@example.test") =>
        client.PostAsJsonAsync("api/form-links/request-own", new RequestOwnFormLinkRequest(token, email));
}
