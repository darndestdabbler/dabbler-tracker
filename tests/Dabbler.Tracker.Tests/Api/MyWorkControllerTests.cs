using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>What the developer finds as their own. They are on Project A and on a second one.</summary>
public sealed class MyWorkControllerTests : IDisposable
{
    private const int Pm = TrackerApiFactory.Pm;
    private const int Developer = TrackerApiFactory.Developer;

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly Project _second;

    public MyWorkControllerTests()
    {
        _pm = _api.CreateClientFor(Pm);
        _developer = _api.CreateClientFor(Developer);
        _second = AddProject("Second");
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task TheirItems_ComeFromEveryProject_ByDueDate_WithoutThoseOfOthers()
    {
        await CreateAsync(_pm, _api.ProjectA, "No date", Developer);
        await CreateAsync(_pm, _api.ProjectA, "Later", Developer, Today.AddDays(5));
        await CreateAsync(_pm, _second, "Late", Developer, Today.AddDays(-1));
        await CreateAsync(_pm, _second, "The PM's", Pm, Today);
        await CreateAsync(_developer, _second, "Reported", assignee: null);

        var mine = await GetAsync(_developer);

        Assert.Equal(
            [
                new(_second.Id, "Second", 1, "REQ-1", "Late", WorkItemStage.Backlog, Today.AddDays(-1), true),
                new(_api.ProjectA.Id, "Project A", 2, "REQ-2", "Later", WorkItemStage.Backlog, Today.AddDays(5), false),
                new(_api.ProjectA.Id, "Project A", 1, "REQ-1", "No date", WorkItemStage.Backlog, null, false)
            ],
            mine.Assigned);
        Assert.Equal(
            [new(_second.Id, "Second", 3, "REQ-3", "Reported", WorkItemStage.Backlog, null, false)], mine.Reported);
        Assert.Equal(
            ["Late", "The PM's", "Later", "No date"], (await GetAsync(_pm)).Reported.Select(i => i.Title));
    }

    [Fact]
    public async Task TheQuestionsToThem_AreThoseThatTheyHaveNotAnswered()
    {
        await CreateAsync(_pm, _api.ProjectA, "One", assignee: null);
        await CreateAsync(_pm, _second, "Two", assignee: null);
        var answered = await AskAsync(_api.ProjectA, "Answered?", Developer);
        await AskAsync(_second, "Which button?", Developer);
        await AskAsync(_api.ProjectA, "Which file?", Developer);
        await AskAsync(_api.ProjectA, "For the PM?", Pm);
        (await _developer.PostAsJsonAsync(
            Comments(_api.ProjectA), new AddCommentRequest("Yes", ReplyToCommentId: answered))).EnsureSuccessStatusCode();

        var mine = await GetAsync(_developer);

        Assert.Equal(
            [("Which button?", "pm", "Second", "Two"), ("Which file?", "pm", "Project A", "One")],
            mine.Questions.Select(q => (q.Text, q.AskedByName, q.Item.ProjectName, q.Item.Title)));
        Assert.Empty(mine.Assigned);
        Assert.Empty(mine.Reported);
    }

    [Fact]
    public async Task TheirForms_SayHowFarEachIs_LastSentFirst()
    {
        await CreateAsync(_pm, _api.ProjectA, "Export", assignee: null);
        var notOpened = _api.AssignForm(_api.ProjectA, Developer);
        _api.Business(db => db.FormAssignments.IgnoreQueryFilters().ExecuteUpdate(set => set.SetProperty(
            a => a.WorkItemId, db.WorkItems.IgnoreQueryFilters().Single().Id)));
        var draft = _api.AssignForm(_second, Developer);
        var submitted = _api.AssignForm(_api.ProjectA, Developer);
        _api.AssignForm(_api.ProjectA, Pm);
        var saved = await StoreAsync(draft.Id, "save-draft");
        var final = await StoreAsync(submitted.Id, "submit");

        var mine = await GetAsync(_developer);

        Assert.Equal(
            [
                new(submitted.Id, "Feedback", _api.ProjectA.Id, "Project A", null, submitted.AssignedAtUtc,
                    AssignmentState.Submitted, final),
                new(draft.Id, "Feedback", _second.Id, "Second", null, draft.AssignedAtUtc, AssignmentState.Draft, saved),
                new(notOpened.Id, "Feedback", _api.ProjectA.Id, "Project A", new(1, "REQ-1", "Export"),
                    notOpened.AssignedAtUtc, AssignmentState.NotOpened, null)
            ],
            mine.Forms);
    }

    [Fact]
    public async Task AProjectThatTheyLeft_IsLeftOut()
    {
        await CreateAsync(_developer, _second, "Reported", assignee: Developer);
        await AskAsync(_second, "Which button?", Developer);
        _api.AssignForm(_second, Developer);
        var before = await GetAsync(_developer);
        Assert.Equal(
            (1, 1, 1, 1), (before.Assigned.Count, before.Reported.Count, before.Questions.Count, before.Forms.Count));

        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.ProjectId == _second.Id && m.UserId == Developer).ExecuteDelete());

        var mine = await GetAsync(_developer);
        Assert.Empty(mine.Assigned);
        Assert.Empty(mine.Reported);
        Assert.Empty(mine.Questions);
        Assert.Empty(mine.Forms);
    }

    private static string Comments(Project project) => $"api/projects/{project.Id}/items/1/comments";

    private static async Task<MyWorkDto> GetAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<MyWorkDto>("api/my-work"))!;

    /// <summary>A project of organization A with the PM and the developer.</summary>
    private Project AddProject(string name) => _api.Business(db =>
    {
        var project = new Project { OrganizationId = TrackerApiFactory.OrganizationA, Name = name };
        db.Add(project);
        db.SaveChanges();
        foreach (var (userId, role) in new[] { (Pm, ProjectRole.PM), (Developer, ProjectRole.Developer) })
        {
            db.Add(new ProjectMember
            {
                OrganizationId = project.OrganizationId, ProjectId = project.Id, UserId = userId, Roles = [role]
            });
        }

        db.SaveChanges();
        return project;
    });

    private static async Task CreateAsync(
        HttpClient client, Project project, string title, int? assignee, DateOnly? due = null) =>
        (await client.PostAsJsonAsync($"api/projects/{project.Id}/items", new CreateWorkItemRequest(
            WorkItemType.Requirement, null, title, "", "", [], assignee, due))).EnsureSuccessStatusCode();

    /// <summary>The PM asks about the project's first item.</summary>
    private async Task<int> AskAsync(Project project, string text, int userId)
    {
        var response = await _pm.PostAsJsonAsync(Comments(project), new AddCommentRequest(text, userId));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AddedCommentDto>())!.Id;
    }

    private async Task<FormResponseDto> StoreAsync(int assignmentId, string action)
    {
        var response = await _developer.PostAsJsonAsync(
            $"api/form-assignments/{assignmentId}/response/{action}",
            new SaveFormResponseRequest(JsonElement.Parse("{}"), null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FormResponseDto>())!;
    }
}
