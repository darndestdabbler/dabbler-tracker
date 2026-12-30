using System.Net;
using System.Net.Http.Json;
using System.Text;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainFormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;
using FormPurpose = Dabbler.Tracker.Shared.Forms.FormPurpose;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormsControllerTests : IDisposable
{
    private const string Definition = """{ "formTitle": "Feedback", "sections": [{ "name": "a" }] }""";

    private readonly TrackerApiFactory _api = new();

    private string FormsUrl => $"api/projects/{_api.ProjectA.Id}/forms";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Create_AsThePm_StoresTheForm_UnderTheProjectsOrganization()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var created = await CreateAsync(client, " Feedback ");

        var form = Assert.Single(StoredForms());
        Assert.Equal((form.Id, "Feedback"), (created.Id, created.Name));
        Assert.Equal("Feedback", form.Name);
        Assert.Equal(_api.ProjectA.Id, form.ProjectId);
        Assert.Equal(TrackerApiFactory.OrganizationA, form.OrganizationId);
    }

    [Fact]
    public async Task Create_WithoutAName_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsJsonAsync(FormsUrl, new CreateFormRequest(" "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Publish_StoresTheDefinitionAsSent()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var form = await CreateAsync(client, "Feedback");

        var response = await PublishAsync(client, form.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new FormVersionDto(form.Id, 1, FormPurpose.Clarify),
            await response.Content.ReadFromJsonAsync<FormVersionDto>());
        var version = Assert.Single(StoredVersions());
        Assert.Equal(TrackerApiFactory.OrganizationA, version.OrganizationId);
        Assert.Equal(form.Id, version.FormDefinitionId);
        Assert.Equal(DomainFormPurpose.Clarify, version.Purpose);
        Assert.Equal(Definition, version.DefinitionJson);
        Assert.Equal(TrackerApiFactory.Pm, version.PublishedByUserId);
    }

    [Fact]
    public async Task Publish_Again_AddsAVersion_NumberedWithinItsOwnForm()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var first = await CreateAsync(client, "First");
        var second = await CreateAsync(client, "Second");

        await PublishAsync(client, first.Id);
        await PublishAsync(client, first.Id);
        await PublishAsync(client, second.Id);

        Assert.Equal(
            [(first.Id, 1), (first.Id, 2), (second.Id, 1)],
            StoredVersions().Select(v => (v.FormDefinitionId, v.VersionNumber)));
    }

    [Fact]
    public async Task Publish_AnInvalidDefinition_Is400_WithEveryReason()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var form = await CreateAsync(client, "Feedback");

        var response = await PublishAsync(client, form.Id, """{"purpose":"Clarify","definition":{}}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(2, problem!.Errors["Definition"].Length);
        Assert.Empty(StoredVersions());
    }

    [Theory]
    [InlineData("""{"purpose":"Clarify"}""")]
    [InlineData("""{"definition":{"formTitle":"Feedback","sections":[{"name":"a"}]}}""")]
    [InlineData("""{"purpose":"Survey","definition":{"formTitle":"Feedback","sections":[{"name":"a"}]}}""")]
    public async Task Publish_WithoutADefinitionOrAKnownPurpose_Is400(string body)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var form = await CreateAsync(client, "Feedback");

        var response = await PublishAsync(client, form.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(StoredVersions());
    }

    [Fact]
    public async Task Publish_AFormOfAnotherProject_Is404()
    {
        var formInB = _api.Business(db =>
        {
            var form = new FormDefinition
            {
                OrganizationId = TrackerApiFactory.OrganizationB,
                ProjectId = _api.ProjectB.Id,
                Name = "Form B"
            };
            db.Add(form);
            db.SaveChanges();
            return form.Id;
        });
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var otherProject = await pm.PostAsJsonAsync("api/projects", new ProjectNameRequest("Second in A"));
        var otherProjectId = (await otherProject.Content.ReadFromJsonAsync<ProjectDto>())!.Id;
        var form = await CreateAsync(pm, "Feedback");

        var acrossOrganizations = await PublishAsync(pm, formInB);
        var acrossProjects = await pm.PostAsync(
            $"api/projects/{otherProjectId}/forms/{form.Id}/versions", Json(ClarifyBody));

        Assert.Equal(HttpStatusCode.NotFound, acrossOrganizations.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, acrossProjects.StatusCode);
        Assert.Empty(StoredVersions());
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    public async Task EveryAction_WithoutTheRole_IsRefused(int userId, HttpStatusCode expected)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var form = await CreateAsync(pm, "Feedback");
        using var client = _api.CreateClientFor(userId);

        var create = await client.PostAsJsonAsync(FormsUrl, new CreateFormRequest("Mine"));
        var publish = await PublishAsync(client, form.Id);

        Assert.Equal([expected, expected], [create.StatusCode, publish.StatusCode]);
        Assert.Single(StoredForms());
        Assert.Empty(StoredVersions());
    }

    [Fact]
    public async Task EveryAction_AsABa_IsAllowed()
    {
        _api.Business(db =>
        {
            db.Add(new ProjectMember
            {
                OrganizationId = TrackerApiFactory.OrganizationA,
                ProjectId = _api.ProjectA.Id,
                UserId = TrackerApiFactory.NotOnTheProject,
                Roles = [ProjectRole.BA]
            });
            return db.SaveChanges();
        });
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        var form = await CreateAsync(ba, "Feedback");
        var publish = await PublishAsync(ba, form.Id);

        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
    }

    private static string ClarifyBody => $$"""{"purpose":"Clarify","definition":{{Definition}}}""";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private async Task<FormDto> CreateAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(FormsUrl, new CreateFormRequest(name));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FormDto>())!;
    }

    private Task<HttpResponseMessage> PublishAsync(HttpClient client, int formId, string? body = null) =>
        client.PostAsync($"{FormsUrl}/{formId}/versions", Json(body ?? ClarifyBody));

    private List<FormDefinition> StoredForms() =>
        _api.Business(db => db.FormDefinitions.IgnoreQueryFilters().ToList());

    private List<FormVersion> StoredVersions() =>
        _api.Business(db => db.FormVersions.IgnoreQueryFilters().OrderBy(v => v.Id).ToList());
}
