using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormAssignmentsControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();
    private readonly FormVersion _version;

    public FormAssignmentsControllerTests()
    {
        _version = PublishedFormIn(_api.ProjectA);
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Assign_AsksTheMember_UnderTheFormsOrganization()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await AssignAsync(client, _api.ProjectA, _version, TrackerApiFactory.Developer);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = Assert.Single(Stored());
        Assert.Equal(
            new FormAssignmentDto(stored.Id, _version.FormDefinitionId, 1, TrackerApiFactory.Developer),
            await response.Content.ReadFromJsonAsync<FormAssignmentDto>());
        Assert.Equal(TrackerApiFactory.OrganizationA, stored.OrganizationId);
        Assert.Equal(_version.Id, stored.FormVersionId);
        Assert.Equal(TrackerApiFactory.Developer, stored.UserId);
        Assert.Equal(TrackerApiFactory.Pm, stored.AssignedByUserId);
        Assert.Null(stored.WorkItemId);
        Assert.Null(stored.BaseRevisionId);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task Assign_SomeoneNotOnTheProject_Is400(int userId)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await AssignAsync(client, _api.ProjectA, _version, userId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["This person is not on the project."], problem!.Errors["UserId"]);
        Assert.Empty(Stored());
    }

    [Fact]
    public async Task Assign_AVersionTheProjectDoesNotHave_Is404()
    {
        var secondInA = _api.Business(db =>
        {
            var project = new Project { OrganizationId = TrackerApiFactory.OrganizationA, Name = "Second in A" };
            db.Add(project);
            db.SaveChanges();
            return project;
        });
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var unpublished = await client.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/forms/{_version.FormDefinitionId}/versions/2/assignments",
            new AssignFormRequest(TrackerApiFactory.Developer));
        var anotherProjects = await AssignAsync(
            client, _api.ProjectA, PublishedFormIn(secondInA), TrackerApiFactory.Developer);
        var anotherOrganizations = await AssignAsync(
            client, _api.ProjectA, PublishedFormIn(_api.ProjectB), TrackerApiFactory.Developer);

        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, anotherProjects.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, anotherOrganizations.StatusCode);
        Assert.Empty(Stored());
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    public async Task Assign_WithoutTheRole_IsRefused(int userId, HttpStatusCode expected)
    {
        using var client = _api.CreateClientFor(userId);

        var response = await AssignAsync(client, _api.ProjectA, _version, TrackerApiFactory.Developer);

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(Stored());
    }

    private static Task<HttpResponseMessage> AssignAsync(
        HttpClient client, Project project, FormVersion version, int userId) =>
        client.PostAsJsonAsync(
            $"api/projects/{project.Id}/forms/{version.FormDefinitionId}/versions/{version.VersionNumber}/assignments",
            new AssignFormRequest(userId));

    private FormVersion PublishedFormIn(Project project) => _api.Business(db =>
    {
        var form = new FormDefinition
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Name = "Feedback"
        };
        db.Add(form);
        db.SaveChanges();

        using var definition = JsonDocument.Parse("""{"formTitle":"Feedback","sections":[{"name":"a"}]}""");
        var version = FormVersion.Publish(
            form, 1, FormPurpose.Verify, definition.RootElement, TrackerApiFactory.Pm, DateTime.UtcNow, out _)!;
        db.Add(version);
        db.SaveChanges();
        return version;
    });

    private List<FormAssignment> Stored() =>
        _api.Business(db => db.FormAssignments.IgnoreQueryFilters().ToList());
}
