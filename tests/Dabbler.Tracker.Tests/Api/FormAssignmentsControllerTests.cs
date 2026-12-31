using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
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

    [Fact]
    public async Task SendLink_MailsTheAssignee_AndTellsTheSenderNothing()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, _version.Id);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await SendLinkAsync(client, _api.ProjectA, _version, assignment);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.Equal("developer@example.test", Assert.Single(_api.Mailer.Sent).Email);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    public async Task SendLink_WithoutTheRole_IsRefused(int userId, HttpStatusCode expected)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, _version.Id);
        using var client = _api.CreateClientFor(userId);

        Assert.Equal(expected, (await SendLinkAsync(client, _api.ProjectA, _version, assignment)).StatusCode);
        Assert.Empty(_api.Mailer.Sent);
    }

    [Fact]
    public async Task SendLink_ForACancelledForm_Is409()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, _version.Id);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        (await client.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/assignments/{assignment.Id}/cancel",
            new CancelAssignmentRequest("Not needed"))).EnsureSuccessStatusCode();

        Assert.Equal(
            HttpStatusCode.Conflict, (await SendLinkAsync(client, _api.ProjectA, _version, assignment)).StatusCode);
        Assert.Empty(_api.Mailer.Sent);
    }

    [Fact]
    public async Task SendLink_ForAnotherVersionsAssignment_Is404()
    {
        var inB = _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);
        var ofAnotherForm = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        Assert.Equal(
            HttpStatusCode.NotFound, (await SendLinkAsync(client, _api.ProjectA, _version, inB)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound, (await SendLinkAsync(client, _api.ProjectA, _version, ofAnotherForm)).StatusCode);
        Assert.Empty(_api.Mailer.Sent);
    }

    [Fact]
    public async Task SendLink_AfterTheAssigneeLeft_Is409()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.NotOnTheProject, _version.Id);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        Assert.Equal(
            HttpStatusCode.Conflict, (await SendLinkAsync(client, _api.ProjectA, _version, assignment)).StatusCode);
    }

    [Fact]
    public async Task Get_ShowsTheAssigneeTheirForm_StampedWithWhatItWasIssuedFor()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, _version.Id);
        var definition = $$$"""
            {"formTitle":"Feedback","sections":[{"name":"a"}],"assignment":{"projectId":{{{_api.ProjectA.Id}}},"assignmentId":{{{assignment.Id}}},"formId":{{{_version.FormDefinitionId}}},"formVersion":1,"issuedTo":"developer@example.test"}}
            """;
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        var assigned = await client.GetFromJsonAsync<AssignedFormDto>($"api/form-assignments/{assignment.Id}");

        Assert.Empty(assigned!.Attachments);
        Assert.Equal(
            new AssignedFormDto(
                assignment.Id,
                "Feedback",
                "Project A",
                definition,
                AnswersJson: null,
                Response: null,
                assigned.Attachments),
            assigned);
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public async Task Get_ShowsTheAssigneeWhatTheyStored(string action)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var answers = JsonDocument.Parse("""{"a":1}""");
        var response = await client.PostAsJsonAsync(
            $"api/form-assignments/{assignment.Id}/response/{action}",
            new SaveFormResponseRequest(answers.RootElement, LastSavedAtUtc: null));

        var assigned = await client.GetFromJsonAsync<AssignedFormDto>($"api/form-assignments/{assignment.Id}");

        Assert.Equal("""{"a":1}""", assigned!.AnswersJson);
        Assert.Equal(await response.Content.ReadFromJsonAsync<FormResponseDto>(), assigned.Response);
    }

    [Fact]
    public async Task Get_ListsTheFilesOfTheAssigneesOwnAnswers()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        var urls = new List<string>();
        foreach (var name in new[] { "one.gif", "two.gif" })
        {
            var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, _version.Id);
            urls.Add($"api/form-assignments/{assignment.Id}");
            using var answers = JsonDocument.Parse("{}");
            (await client.PostAsJsonAsync(
                urls[^1] + "/response/save-draft", new SaveFormResponseRequest(answers.RootElement, null)))
                .EnsureSuccessStatusCode();
            using var file = new MultipartFormDataContent { { new ByteArrayContent("GIF89a"u8.ToArray()), "file", name } };
            (await client.PostAsync(urls[^1] + "/response/attachments", file)).EnsureSuccessStatusCode();
        }

        var assigned = await client.GetFromJsonAsync<AssignedFormDto>(urls[0]);

        Assert.Equal("one.gif", Assert.Single(assigned!.Attachments).FileName);
    }

    [Theory]
    [InlineData(TrackerApiFactory.Pm)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task Get_AnotherPersonsAssignment_Is404(int userId)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        using var client = _api.CreateClientFor(userId);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync($"api/form-assignments/{assignment.Id}")).StatusCode);
    }

    [Fact]
    public async Task Get_AfterLeavingTheProject_Is404()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.NotOnTheProject);
        using var client = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync($"api/form-assignments/{assignment.Id}")).StatusCode);
    }

    [Fact]
    public async Task ASessionLimitedToOneAssignment_ReachesNothingElse()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        var another = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        client.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, assignment.Id.ToString());

        Assert.Equal(
            HttpStatusCode.OK, (await client.GetAsync($"api/form-assignments/{assignment.Id}")).StatusCode);
        foreach (var url in new[]
                 {
                     $"api/form-assignments/{another.Id}", $"api/form-assignments/{assignment.Id}0",
                     "api/projects", $"api/projects/{_api.ProjectA.Id}", "api/me"
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        }

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await AssignAsync(client, _api.ProjectA, _version, TrackerApiFactory.Developer)).StatusCode);
    }

    [Fact]
    public async Task ASessionWhoseLimitCannotBeRead_ReachesNothing()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        client.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, "abc");

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.GetAsync($"api/form-assignments/{assignment.Id}")).StatusCode);
    }

    private static Task<HttpResponseMessage> SendLinkAsync(
        HttpClient client, Project project, FormVersion version, FormAssignment assignment) =>
        client.PostAsync(
            $"api/projects/{project.Id}/forms/{version.FormDefinitionId}/versions/{version.VersionNumber}"
                + $"/assignments/{assignment.Id}/links",
            content: null);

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
