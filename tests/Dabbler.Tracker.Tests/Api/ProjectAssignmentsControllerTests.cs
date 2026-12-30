using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Who sees everyone's assignments on Project A, and what they see.</summary>
public sealed class ProjectAssignmentsControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public ProjectAssignmentsControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Assignments => $"api/projects/{_api.ProjectA.Id}/assignments";

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task List_SaysOfEachAssignment_WhatItAsksOfWhom_AndHowFarTheyAre_LastSentFirst()
    {
        var notOpened = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var draft = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var submitted = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);
        var saved = await StoreAsync(_developer, draft, "save-draft");
        var final = await StoreAsync(_pm, submitted, "submit");

        var listed = await ListAsync(_pm);

        var developer = new AssigneeDto(TrackerApiFactory.Developer, "developer");
        var pm = new AssigneeDto(TrackerApiFactory.Pm, "pm");
        Assert.Equal("Project A", listed.ProjectName);
        Assert.Equal([developer, pm], listed.People);
        Assert.Equal(
            [
                new(submitted.Id, "Feedback", false, null, null, pm, submitted.AssignedAtUtc,
                    AssignmentState.Submitted, final),
                new(draft.Id, "Feedback", false, null, null, developer, draft.AssignedAtUtc,
                    AssignmentState.Draft, saved),
                new(notOpened.Id, "Feedback", false, null, null, developer, notOpened.AssignedAtUtc,
                    AssignmentState.NotOpened, null)
            ],
            listed.Assignments);
    }

    [Theory]
    [InlineData(RefinementKind.Clarify, FormPurpose.Clarify, false)]
    [InlineData(RefinementKind.Verify, FormPurpose.Verify, true)]
    [InlineData(RefinementKind.Check, FormPurpose.Verify, false)]
    public async Task List_NamesTheItemAndTheRound_AndWhetherItAsksForATest(
        RefinementKind kind, FormPurpose purpose, bool isTest)
    {
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        var created = await _pm.PostAsJsonAsync(items, new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export", "", "As a file", []));
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>())!;
        (await _pm.PostAsJsonAsync($"{items}/1/transition", new TransitionWorkItemRequest(
            item.RowVersion, WorkItemStage.Clarify, null, null))).EnsureSuccessStatusCode();
        _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        SendInSecondRound(kind, purpose);

        var listed = Assert.Single((await ListAsync(_pm)).Assignments);

        Assert.Equal(new AssignmentItemDto(1, "REQ-1", "Export"), listed.Item);
        Assert.Equal(new AssignmentRoundDto(Enum.Parse<RoundKind>(kind.ToString()), 2), listed.Round);
        Assert.Equal(isTest, listed.IsTest);
    }

    [Fact]
    public async Task List_IsNarrowedToAPersonAndToAState_AndStillNamesEveryone()
    {
        var notOpened = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var draft = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var submitted = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var pms = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        await StoreAsync(_developer, draft, "save-draft");
        await StoreAsync(_developer, submitted, "submit");

        async Task AssertListsAsync(string query, params FormAssignment[] expected)
        {
            var listed = await ListAsync(_pm, query);
            Assert.Equal(expected.Select(a => a.Id), listed.Assignments.Select(a => a.Id));
            Assert.Equal(["developer", "pm"], listed.People.Select(person => person.Name));
        }

        await AssertListsAsync($"?userId={TrackerApiFactory.Pm}", pms);
        await AssertListsAsync("?state=NotOpened", pms, notOpened);
        await AssertListsAsync("?state=Draft", draft);
        await AssertListsAsync("?state=Submitted", submitted);
        await AssertListsAsync($"?userId={TrackerApiFactory.Developer}&state=NotOpened", notOpened);
        await AssertListsAsync($"?userId={TrackerApiFactory.Pm}&state=Draft");
        Assert.Equal(HttpStatusCode.BadRequest, (await _pm.GetAsync(Assignments + "?state=Lost")).StatusCode);
    }

    [Fact]
    public async Task Get_ShowsTheFormAsItsPersonStoredIt_WithItsFiles()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var blank = await GetAsync(assignment);
        Assert.Equal("""{"formTitle":"Feedback","sections":[{"name":"a"}]}""", blank.DefinitionJson);
        Assert.Null(blank.AnswersJson);
        Assert.Empty(blank.Attachments);
        Assert.Equal(AssignmentState.NotOpened, blank.Assignment.State);

        var saved = await StoreAsync(_developer, assignment, "save-draft");
        using var file = new MultipartFormDataContent { { new ByteArrayContent("GIF89a"u8.ToArray()), "file", "one.gif" } };
        (await _developer.PostAsync($"api/form-assignments/{assignment.Id}/response/attachments", file))
            .EnsureSuccessStatusCode();
        await StoreAsync(_pm, _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm), "save-draft");

        var draft = await GetAsync(assignment);

        Assert.Equal("""{"a":1}""", draft.AnswersJson);
        Assert.Equal("one.gif", Assert.Single(draft.Attachments).FileName);
        Assert.Equal(
            new ProjectAssignmentDto(
                assignment.Id, "Feedback", false, null, null, new(TrackerApiFactory.Developer, "developer"),
                assignment.AssignedAtUtc, AssignmentState.Draft, saved),
            draft.Assignment);
    }

    [Fact]
    public async Task Get_AnAssignmentTheProjectDoesNotHave_Is404()
    {
        var inB = _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);

        Assert.Equal(HttpStatusCode.NotFound, (await _pm.GetAsync($"{Assignments}/{inB.Id}")).StatusCode);
    }

    [Fact]
    public async Task ASystemAdmin_SeesThem_OnTheProjectOrNot_InTheirOrganizationOnly()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        foreach (var userId in new[]
                 {
                     TrackerApiFactory.NotOnTheProject, TrackerApiFactory.Developer, TrackerApiFactory.PmInB
                 })
        {
            _api.MakeSystemAdmin(userId);
        }

        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var adminOfB = _api.CreateClientFor(TrackerApiFactory.PmInB);

        Assert.Single((await ListAsync(admin)).Assignments);
        Assert.Single((await ListAsync(_developer)).Assignments);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Assignments}/{assignment.Id}")).StatusCode);
        foreach (var url in new[] { Assignments, $"{Assignments}/{assignment.Id}" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await adminOfB.GetAsync(url)).StatusCode);
        }
    }

    [Theory]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    public async Task AnyoneElse_IsRefused_EvenTheirOwn(int userId, HttpStatusCode expected)
    {
        var own = _api.AssignForm(_api.ProjectA, userId);
        using var client = _api.CreateClientFor(userId);

        foreach (var url in new[] { Assignments, $"{Assignments}/{own.Id}" })
        {
            var response = await client.GetAsync(url);

            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.Forbidden)
            {
                Assert.Equal(
                    "Only a PM of the project or a SystemAdmin can do this.",
                    (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
            }
        }
    }

    private async Task<ProjectAssignmentsDto> ListAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<ProjectAssignmentsDto>(Assignments + query))!;

    private async Task<ProjectAssignmentAnswersDto> GetAsync(FormAssignment assignment) =>
        (await _pm.GetFromJsonAsync<ProjectAssignmentAnswersDto>($"{Assignments}/{assignment.Id}"))!;

    private static async Task<FormResponseDto> StoreAsync(HttpClient client, FormAssignment assignment, string action)
    {
        using var answers = JsonDocument.Parse("""{"a":1}""");
        var response = await client.PostAsJsonAsync(
            $"api/form-assignments/{assignment.Id}/response/{action}",
            new SaveFormResponseRequest(answers.RootElement, LastSavedAtUtc: null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FormResponseDto>())!;
    }

    /// <summary>
    /// Makes the one assignment part of the one item's round 2 of this kind,
    /// with a form of this purpose. The rows are set as each kind of round
    /// leaves them, without the run and the build that two of them need.
    /// </summary>
    private void SendInSecondRound(RefinementKind kind, FormPurpose purpose) => _api.Business(db =>
    {
        var item = db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single();
        var round = RefinementRound.RequestClarification(
            item, 2, [TrackerApiFactory.Developer], null, TrackerApiFactory.Pm, DateTime.UtcNow, out _)!;
        db.Add(round);
        db.SaveChanges();
        db.RefinementRounds.IgnoreQueryFilters().ExecuteUpdate(set => set.SetProperty(r => r.Kind, kind));
        db.FormVersions.IgnoreQueryFilters().ExecuteUpdate(set => set.SetProperty(v => v.Purpose, purpose));
        return db.FormAssignments.IgnoreQueryFilters().ExecuteUpdate(set => set
            .SetProperty(a => a.WorkItemId, item.Id)
            .SetProperty(a => a.RefinementRoundId, round.Id));
    });
}
