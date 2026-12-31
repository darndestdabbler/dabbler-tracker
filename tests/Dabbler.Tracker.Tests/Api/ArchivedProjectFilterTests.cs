using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Whom the filter answers, and what it covers. Each controller's tests have its own changes.</summary>
public sealed class ArchivedProjectFilterTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string ProjectUrl => $"api/projects/{_api.ProjectA.Id}";

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData(TrackerApiFactory.Pm, HttpStatusCode.Conflict)]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Conflict)]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    public async Task OnlyThoseOnTheProject_AreToldThatItIsArchived(int userId, HttpStatusCode expected)
    {
        await _api.ArchiveProjectAAsync();
        using var client = _api.CreateClientFor(userId);

        var response = await client.PutAsJsonAsync(ProjectUrl, new ProjectNameRequest("Renamed"));

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.Conflict, (await response.Content.ReadAsStringAsync()).Contains("archived"));
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.Conflict)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    public async Task ASystemAdmin_IsToldInTheProjectsOrganizationOnly(int userId, HttpStatusCode expected)
    {
        _api.MakeSystemAdmin(userId);
        await _api.ArchiveProjectAAsync();
        using var admin = _api.CreateClientFor(userId);

        var response = await admin.PutAsJsonAsync(ProjectUrl, new ProjectNameRequest("Renamed"));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ReadingAnArchivedProject_Works()
    {
        await _api.ArchiveProjectAAsync();
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        foreach (var url in new[] { ProjectUrl, $"{ProjectUrl}/members", $"{ProjectUrl}/items" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
        }
    }

    /// <summary>A new action that changes something is covered, or is named here.</summary>
    [Fact]
    public void EveryChange_IsCovered_ButForTheseActions()
    {
        var notCovered = _api.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(action => action.EndpointMetadata.OfType<HttpMethodMetadata>()
                .Any(methods => methods.HttpMethods.Any(method => method is not ("GET" or "HEAD"))))
            .Where(action =>
                action.EndpointMetadata.OfType<AllowOnArchivedProjectAttribute>().Any()
                || !(action.AttributeRouteInfo!.Template!.Contains("{projectId:int}")
                    || action.AttributeRouteInfo.Template.Contains("{assignmentId:int}")
                    || action.AttributeRouteInfo.Template.StartsWith(ApiRoutes.Dabbler)))
            .Select(action => $"{action.ControllerName}.{action.ActionName}");

        Assert.Equal(
            [
                "Drafting.Preview", "FormLinks.Redeem", "FormLinks.RequestOwn", "Projects.Archive", "Projects.Create",
                "Projects.Restore", "Projects.StepIn", "Users.Change", "Users.DeletePersonalData"
            ],
            notCovered.Order());
    }
}
