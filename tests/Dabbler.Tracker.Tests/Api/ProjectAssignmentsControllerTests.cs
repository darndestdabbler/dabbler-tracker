using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;
using RefinementOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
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
        await CreateItemInClarifyAsync();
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

    [Fact]
    public async Task Correct_StoresASecondSignedRecord_AndKeepsThePersonsOwnAnswers()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");
        var own = await GetAsync(assignment);
        Assert.True(own.CanCorrect);
        Assert.Null(own.LastCorrection);

        Assert.Equal(HttpStatusCode.NoContent, (await CorrectAsync(_pm, assignment, """{"a":2}""")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent, (await CorrectAsync(_pm, assignment, """{"a":3}""", "Again", 1)).StatusCode);

        var corrected = await GetAsync(assignment);
        Assert.Equal("""{"a":3}""", corrected.AnswersJson);
        Assert.Equal(
            (2, "pm", "Again"),
            (corrected.LastCorrection!.Number, corrected.LastCorrection.CorrectedByName, corrected.LastCorrection.Reason));
        Assert.Equal(own.Assignment, corrected.Assignment);
        var seenByThePerson = (await _developer.GetFromJsonAsync<AssignedFormDto>($"api/form-assignments/{assignment.Id}"))!;
        Assert.Equal(corrected.LastCorrection, seenByThePerson.LastCorrection);
        Assert.Equal("""{"a":3}""", seenByThePerson.AnswersJson);

        var stored = Response(assignment);
        Assert.Equal("""{"a":1}""", stored.DataJson);
        Assert.Equal(
            [(1, """{"a":2}""", "They called", "pm@example.test"), (2, """{"a":3}""", "Again", "pm@example.test")],
            stored.Corrections.Select(c => (c.Number, c.DataJson, c.Reason, c.UserEmail)));
        var signatures = _api.Services.GetRequiredService<ISignatureService>();
        Assert.True(stored.Verify(signatures));
        Assert.All(stored.Corrections, correction => Assert.True(correction.Verify(stored, signatures)));
    }

    [Fact]
    public async Task Correct_FromAnswersThatWereCorrectedSince_Is409()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");
        await CorrectAsync(_pm, assignment, """{"a":2}""");

        await AssertConflictAsync(
            "This form was corrected, or its round decided, since you opened it. Reload the page to continue from there.",
            await CorrectAsync(_pm, assignment, """{"a":3}"""));

        Assert.Single(Response(assignment).Corrections);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("save-draft")]
    public async Task Correct_AFormThatIsNotSubmitted_Is409(string? action)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        if (action is not null)
        {
            await StoreAsync(_developer, assignment, action);
        }

        Assert.False((await GetAsync(assignment)).CanCorrect);
        await AssertConflictAsync(
            "Only a submitted form can be corrected.", await CorrectAsync(_pm, assignment, """{"a":2}"""));
    }

    [Theory]
    [InlineData(RefinementKind.Clarify, FormPurpose.Clarify)]
    [InlineData(RefinementKind.Verify, FormPurpose.Verify)]
    [InlineData(RefinementKind.Check, FormPurpose.Verify)]
    public async Task Correct_OnceTheRoundIsDecided_Is409(RefinementKind kind, FormPurpose purpose)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");
        await CreateItemInClarifyAsync();
        SendInSecondRound(kind, purpose);
        Assert.Equal(HttpStatusCode.NoContent, (await CorrectAsync(_pm, assignment, """{"a":2}""")).StatusCode);
        _api.Business(db => db.RefinementRounds.IgnoreQueryFilters().ExecuteUpdate(
            set => set.SetProperty(r => r.Outcome, RefinementOutcome.Accepted)));

        Assert.False((await GetAsync(assignment)).CanCorrect);
        await AssertConflictAsync(
            "This round was already decided.", await CorrectAsync(_pm, assignment, """{"a":3}""", last: 1));

        Assert.Single(Response(assignment).Corrections);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task Correct_WithoutAReason_Is400(string? reason)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");

        Assert.Equal(
            HttpStatusCode.BadRequest, (await CorrectAsync(_pm, assignment, """{"a":2}""", reason!)).StatusCode);

        Assert.Empty(Response(assignment).Corrections);
    }

    [Fact]
    public async Task Correct_IsForAPmOrASystemAdmin_NotForThePersonThemselves()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");
        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);

        Assert.Equal(HttpStatusCode.Forbidden, (await CorrectAsync(_developer, assignment, "{}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CorrectAsync(admin, assignment, "{}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CorrectAsync(pmInB, assignment, "{}")).StatusCode);
        Assert.Empty(Response(assignment).Corrections);

        _api.MakeSystemAdmin(TrackerApiFactory.NotOnTheProject);
        Assert.Equal(HttpStatusCode.NoContent, (await CorrectAsync(admin, assignment, "{}")).StatusCode);
        Assert.Equal("other", (await GetAsync(assignment)).LastCorrection!.CorrectedByName);
        var inB = _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);
        Assert.Equal(HttpStatusCode.NotFound, (await CorrectAsync(_pm, inB, "{}")).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("save-draft")]
    public async Task Cancel_AFormThatIsNotSubmitted_TakesNoAnswersAnyMore_AndSaysByWhomAndWhy(string? action)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var saved = action is null ? null : await StoreAsync(_developer, assignment, action);
        Assert.True((await ListAsync(_pm)).CanCancel);

        Assert.Equal(HttpStatusCode.NoContent, (await CancelAsync(_pm, assignment)).StatusCode);

        var listed = Assert.Single((await ListAsync(_pm, "?state=Cancelled")).Assignments);
        Assert.Equal((AssignmentState.Cancelled, saved), (listed.State, listed.Response));
        Assert.Equal(("pm", "Not needed"), (listed.Cancellation!.CancelledByName, listed.Cancellation.Reason));
        Assert.Empty((await ListAsync(_pm, "?state=NotOpened")).Assignments);
        Assert.Empty((await ListAsync(_pm, "?state=Draft")).Assignments);
        Assert.Equal(listed, (await GetAsync(assignment)).Assignment);

        var own = $"api/form-assignments/{assignment.Id}";
        Assert.Equal(listed.Cancellation, (await _developer.GetFromJsonAsync<AssignedFormDto>(own))!.Cancellation);
        Assert.Empty((await _developer.GetFromJsonAsync<MyWorkDto>("api/my-work"))!.Forms);
        foreach (var store in new[] { "save-draft", "submit" })
        {
            await AssertConflictAsync("This form was cancelled.", await _developer.PostAsJsonAsync(
                $"{own}/response/{store}", new SaveFormResponseRequest(JsonElement.Parse("{}"), saved?.SavedAtUtc)));
        }

        if (saved is not null)
        {
            using var file = new MultipartFormDataContent { { new ByteArrayContent("GIF89a"u8.ToArray()), "file", "one.gif" } };
            await AssertConflictAsync(
                "This form was cancelled.", await _developer.PostAsync($"{own}/response/attachments", file));
        }

        await AssertConflictAsync("This form was already cancelled.", await CancelAsync(_pm, assignment));
    }

    [Fact]
    public async Task Cancel_ASubmittedForm_Is409_AndItCanStillBeCorrected()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await StoreAsync(_developer, assignment, "submit");

        await AssertConflictAsync(
            "This form was already submitted. Correct its answers instead.", await CancelAsync(_pm, assignment));

        var kept = await GetAsync(assignment);
        Assert.Equal((AssignmentState.Submitted, true), (kept.Assignment.State, kept.CanCorrect));
        Assert.Null(kept.Assignment.Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, (await CorrectAsync(_pm, assignment, """{"a":2}""")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancellationAndASubmission_AtTheSameMoment_AreNotBothStored(bool isSubmittedFirst)
    {
        var id = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer).Id;
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TrackerDbContext>();
        var assignment = db.FormAssignments.IgnoreQueryFilters().Single(a => a.Id == id);

        // What the other request does between this one's read and its save.
        if (isSubmittedFirst)
        {
            await StoreAsync(_developer, assignment, "submit");
            Assert.Null(assignment.Cancel(null, "Not needed", TrackerApiFactory.Pm, DateTime.UtcNow));
        }
        else
        {
            await CancelAsync(_pm, assignment);
            Assert.Null(assignment.NoteSubmission());
        }

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task Cancel_WithoutAReason_Is400(string? reason)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);

        Assert.Equal(HttpStatusCode.BadRequest, (await CancelAsync(_pm, assignment, reason!)).StatusCode);

        Assert.Equal(AssignmentState.NotOpened, (await GetAsync(assignment)).Assignment.State);
    }

    [Fact]
    public async Task Cancel_IsForAPmOfTheProject_NotForASystemAdminWhoOnlyReads()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var inB = _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);
        _api.MakeSystemAdmin(TrackerApiFactory.NotOnTheProject);
        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);

        Assert.Equal(HttpStatusCode.Forbidden, (await CancelAsync(_developer, assignment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(admin, assignment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(pmInB, assignment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(_pm, inB)).StatusCode);
        Assert.False((await ListAsync(admin)).CanCancel);
        Assert.Equal(AssignmentState.NotOpened, (await GetAsync(assignment)).Assignment.State);
    }

    private Task<HttpResponseMessage> CancelAsync(
        HttpClient client, FormAssignment assignment, string reason = "Not needed") =>
        client.PostAsJsonAsync($"{Assignments}/{assignment.Id}/cancel", new CancelAssignmentRequest(reason));

    private Task<HttpResponseMessage> CorrectAsync(
        HttpClient client, FormAssignment assignment, string json, string reason = "They called", int? last = null) =>
        client.PostAsJsonAsync(
            $"{Assignments}/{assignment.Id}/corrections",
            new CorrectFormRequest(JsonElement.Parse(json), reason, last));

    private FormResponse Response(FormAssignment assignment) => _api.Business(db => db.FormResponses
        .IgnoreQueryFilters().Include(r => r.Corrections).Single(r => r.FormAssignmentId == assignment.Id));

    private static async Task AssertConflictAsync(string reason, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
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

    private async Task CreateItemInClarifyAsync()
    {
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        var created = await _pm.PostAsJsonAsync(items, new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export", "", "As a file", []));
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>())!;
        (await _pm.PostAsJsonAsync($"{items}/1/transition", new TransitionWorkItemRequest(
            item.RowVersion, WorkItemStage.Clarify, null, null))).EnsureSuccessStatusCode();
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
