using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, REQ-2 and REQ-3; project B, of another organization, has REQ-1.</summary>
public sealed class DeploymentsControllerTests : IAsyncLifetime
{
    private static readonly DateTimeOffset DeployedAt = new(2026, 12, 23, 9, 30, 0, TimeSpan.FromHours(-5));

    private static readonly RecordDeploymentRequest Build = new(
        DeploymentEnvironment.Test, "https://test.example.com", "1.4.2", "78dd8ee", DeployedAt, [2, 1, 2]);

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly HttpClient _pmInB;

    public DeploymentsControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
    }

    private string ProjectA => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}";

    private string ProjectB => $"{ApiRoutes.Projects}/{_api.ProjectB.Id}";

    private string Deployments => ProjectA + "/deployments";

    public async Task InitializeAsync()
    {
        foreach (var (client, project) in new[] { (_pm, ProjectA), (_pm, ProjectA), (_pm, ProjectA), (_pmInB, ProjectB) })
        {
            (await client.PostAsJsonAsync(
                project + "/items",
                new CreateWorkItemRequest(WorkItemType.Requirement, null, "Export", "", "", [])))
                .EnsureSuccessStatusCode();
        }
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _pmInB.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Record_KeepsTheDeployment_AndShowsItInTheTimelineOfTheItemsItCarries()
    {
        await RecordAsync(HttpStatusCode.OK, Build, _developer);

        var deployment = Assert.Single(await ListAsync(_pm));
        Assert.Equal(
            (DeploymentEnvironment.Test, "https://test.example.com", "1.4.2", "78dd8ee"),
            (deployment.Environment, deployment.Url, deployment.BuildVersion, deployment.CommitSha));
        Assert.Equal(new DateTime(2026, 12, 23, 14, 30, 0), deployment.DeployedAtUtc);
        Assert.Equal([1, 2], deployment.ItemNumbers);
        foreach (var number in new[] { 1, 2 })
        {
            var entry = (await TimelineAsync(number))[^1];
            Assert.Equal(
                (TimelineEntryKind.Deployed, "developer", "Build 1.4.2 to Test"),
                (entry.Kind, entry.UserName, entry.Reason));
        }

        Assert.Single(await TimelineAsync(3));
    }

    [Fact]
    public async Task Record_WithoutAnAddress_KeepsAndListsTheDeployment()
    {
        await RecordAsync(
            HttpStatusCode.OK,
            new { Build.Environment, Build.BuildVersion, Build.CommitSha, Build.DeployedAt, Build.ItemNumbers });

        var deployment = Assert.Single(await ListAsync(_pm));
        Assert.Null(deployment.Url);
        Assert.Equal("1.4.2", deployment.BuildVersion);
    }

    [Fact]
    public async Task List_HasTheLatestDeploymentFirst_HoweverLateItWasRecorded()
    {
        await RecordAsync(HttpStatusCode.OK, Build with { BuildVersion = "2", DeployedAt = DeployedAt.AddMinutes(2) });
        await RecordAsync(HttpStatusCode.OK, Build with { BuildVersion = "1", DeployedAt = DeployedAt.AddMinutes(1) });
        await RecordAsync(HttpStatusCode.OK, Build with
        {
            BuildVersion = "3", DeployedAt = DeployedAt.AddMinutes(3), Environment = DeploymentEnvironment.Production
        });

        Assert.Equal(["3", "2", "1"], (await ListAsync(_pm)).Select(d => d.BuildVersion));
    }

    [Fact]
    public async Task Record_WithWrongDetails_Is400_AndKeepsNothing()
    {
        var unknown = await RecordAsync(HttpStatusCode.BadRequest, Build with { ItemNumbers = [1, 7, 8] });
        Assert.Equal(
            "The project has no item with this number: 7, 8.",
            Assert.Single((await unknown.Content.ReadFromJsonAsync<ValidationProblemDetails>())!
                .Errors[nameof(RecordDeploymentRequest.ItemNumbers)]));
        var none = await RecordAsync(HttpStatusCode.BadRequest, Build with { ItemNumbers = [] });
        Assert.Equal(
            "A deployment needs the items it carries.",
            Assert.Single((await none.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors[""]));

        await RecordAsync(HttpStatusCode.BadRequest, Build with { Url = "test.example.com" });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { Url = "https://a.example/" + new string('a', 2000) });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { BuildVersion = " " });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { CommitSha = "main" });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { Environment = null });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { DeployedAt = null });
        await RecordAsync(HttpStatusCode.BadRequest, Build with { DeployedAt = DateTimeOffset.UtcNow.AddHours(1) });
        await RecordAsync(HttpStatusCode.BadRequest, new { Build.Url });

        Assert.Empty(await ListAsync(_pm));
        Assert.Single(await TimelineAsync(1));
    }

    [Fact]
    public async Task Deployments_AreRecordedByAPmBaOrDeveloper_AndSeenByEveryMember()
    {
        await RecordAsync(HttpStatusCode.OK, Build);
        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.EndUser];
            return db.SaveChanges();
        });

        await RecordAsync(HttpStatusCode.Forbidden, Build, _developer);

        Assert.Single(await ListAsync(_developer));
    }

    [Fact]
    public async Task Deployments_AreHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject()
    {
        await RecordAsync(HttpStatusCode.OK, Build);
        using var notOnTheProject = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        foreach (var client in new[] { _pmInB, notOnTheProject })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Deployments)).StatusCode);
            await RecordAsync(HttpStatusCode.NotFound, Build, client);
        }

        Assert.Single(await ListAsync(_pm));
        Assert.Empty((await _pmInB.GetFromJsonAsync<List<DeploymentDto>>(ProjectB + "/deployments"))!);
    }

    private async Task<HttpResponseMessage> RecordAsync(
        HttpStatusCode expected, object deployment, HttpClient? client = null)
    {
        var response = await (client ?? _pm).PostAsJsonAsync(Deployments, deployment);
        Assert.Equal(expected, response.StatusCode);
        return response;
    }

    private async Task<List<DeploymentDto>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<DeploymentDto>>(Deployments))!;

    private async Task<List<TimelineEntryDto>> TimelineAsync(int number) =>
        (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>($"{ProjectA}/items/{number}/timeline"))!;
}
