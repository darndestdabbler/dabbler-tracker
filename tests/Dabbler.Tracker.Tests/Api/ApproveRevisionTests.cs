using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using RefinementOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1, which is in Clarify with one round. Its form was sent
/// to the developer, who answered it, and to the PM, who did not.
/// </summary>
public sealed class ApproveRevisionTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private int[] _assignmentIds = [];

    public ApproveRevisionTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _api.Synthesizer.Synthesize = request => new(Proposal(request), null);
    }

    public async Task InitializeAsync()
    {
        await SucceedAsync(_pm.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/items",
            new CreateWorkItemRequest(
                WorkItemType.Requirement, null, "Export", "Get it out", "As a file", [new(null, "It is a file")])));
        await SucceedAsync(MoveAsync(WorkItemStage.Clarify));
        await SucceedAsync(_pm.PostAsJsonAsync(
            Item + "/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer, TrackerApiFactory.Pm])));
        await SucceedAsync(_pm.PutAsJsonAsync(Round + "/draft", new SubmitFormDraftRequest(Form())));
        var sent = await _pm.PostAsJsonAsync(Round + "/send", new SendRoundRequest(Form()));
        _assignmentIds = (await sent.Content.ReadFromJsonAsync<List<SentFormDto>>())!
            .Select(form => form.Assignment.Id).ToArray();
        await SucceedAsync(AnswerAsync(_developer, _assignmentIds[0], "CSV"));
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Propose_GivesTheSynthesizerTheSubmittedAnswers_AndChangesOnlyTheRound()
    {
        await SaveDraftAnswerAsync();
        var before = await _pm.GetStringAsync(Item);

        AssertStatus(HttpStatusCode.NoContent, await ProposeAsync());

        var request = Assert.Single(_api.Synthesizer.Requests);
        Assert.Equal("As a file", request.Item.CurrentRevision.SpecificationMarkdown);
        Assert.Same(request.Item.CurrentRevision, request.BaseRevision);
        var answer = Assert.Single(request.Answers);
        Assert.Equal(new AnswerReference(_assignmentIds[0], "q1"), answer.Reference);
        Assert.Equal(("Question 1", "CSV", "The list"), (answer.Question, answer.Answer, answer.Step));
        Assert.Equal([ProjectRole.Developer], answer.Roles);
        Assert.Equal(before, await _pm.GetStringAsync(Item));
    }

    [Fact]
    public async Task Get_ShowsTheProposal_WithTheAnswerBehindEachChange()
    {
        Assert.Null((await GetProposalAsync()).Proposal);
        await SucceedAsync(ProposeAsync());

        var proposal = (await GetProposalAsync()).Proposal!;

        Assert.Equal((1, false, "Look"), (proposal.RevisionNumber, proposal.IsOutdated, proposal.Note));
        Assert.Equal("As a file\nIn CSV", proposal.SpecificationMarkdown);
        Assert.Equal(
            [("As a file", "As a file"), (null, "In CSV")],
            proposal.Specification.Select(part => (part.Before, part.After)));
        Assert.Empty(proposal.Specification[0].Answers);
        Assert.Equal(
            new ProposalAnswerDto("developer", "Question 1", "CSV", "The list"), Assert.Single(proposal.Specification[1].Answers));
        var criterion = Assert.Single(proposal.AcceptanceCriteria);
        Assert.Equal((await GetItemAsync()).CurrentRevision.AcceptanceCriteria[0].Id, criterion.CriterionId);
    }

    [Fact]
    public async Task ACorrectedAnswer_DropsTheProposal_AndIsWhatTheNextOneIsMadeFrom()
    {
        await SucceedAsync(ProposeAsync());

        await SucceedAsync(CorrectAsync("JSON"));

        Assert.Null((await GetProposalAsync()).Proposal);
        await AssertRefusedAsync("There is no proposed revision to approve.", ApproveAsync());
        await SucceedAsync(ProposeAsync());
        Assert.Equal("JSON", Assert.Single(_api.Synthesizer.Requests[1].Answers).Answer);
        Assert.Equal("JSON", (await GetProposalAsync()).Proposal!.Specification[1].Answers[0].Answer);
    }

    [Fact]
    public async Task AnAnswerCorrectedWhileTheRevisionIsProposed_DropsWhatWasProposed()
    {
        _api.Synthesizer.Synthesize = request =>
        {
            // The client's own thread waits for the proposal.
            SucceedAsync(CorrectAsync("JSON")).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            return new(Proposal(request), null);
        };

        await AssertRefusedAsync(
            "The round changed while the revision was being proposed. Reload the page to see it.", ProposeAsync());

        Assert.Null((await GetProposalAsync()).Proposal);
    }

    [Fact]
    public async Task Approve_OfTheProposalAsItIs_SavesAndApprovesTheRevision_AndClosesTheRound()
    {
        await SucceedAsync(ProposeAsync());

        AssertStatus(HttpStatusCode.NoContent, await ApproveAsync());

        var item = await GetItemAsync();
        Assert.Equal(
            (2, "As a file\nIn CSV", "Get it out"),
            (item.CurrentRevision.RevisionNumber, item.CurrentRevision.SpecificationMarkdown, item.CurrentRevision.Summary));
        Assert.Equal("It is a CSV file", Assert.Single(item.CurrentRevision.AcceptanceCriteria).Text);
        AssertDecided(RefinementOutcome.Accepted, approved: 2);
        var approved = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline"))![^1];
        Assert.Equal(
            (TimelineEntryKind.Approved, "pm", "Revision 2"), (approved.Kind, approved.UserName, approved.Reason));

        // It stays there to read.
        Assert.False((await GetProposalAsync()).Proposal!.IsOutdated);
        await AssertRefusedAsync("This round was already decided.", ApproveAsync());
        await AssertRefusedAsync("This round was already decided.", NoChangeAsync());
        await AssertRefusedAsync("This round was already decided.", ProposeAsync());
    }

    [Fact]
    public async Task Approve_WithEdits_SavesWhatThePersonMadeOfIt()
    {
        await SucceedAsync(ProposeAsync());

        AssertStatus(HttpStatusCode.NoContent, await ApproveAsync(specification: "In CSV and Excel"));

        Assert.Equal("In CSV and Excel", (await GetItemAsync()).CurrentRevision.SpecificationMarkdown);
        AssertDecided(RefinementOutcome.AcceptedWithEdits, approved: 2);
    }

    [Fact]
    public async Task NoChangeNeeded_ApprovesTheCurrentRevision_WithoutAProposal()
    {
        AssertStatus(HttpStatusCode.NoContent, await NoChangeAsync());

        Assert.Equal(1, (await GetItemAsync()).CurrentRevision.RevisionNumber);
        AssertDecided(RefinementOutcome.NoChangeNeeded, approved: 1);
    }

    [Fact]
    public async Task WhenTheItemChangedMeanwhile_TheAnswersAreKept_AndTheProposalIsBuiltOnTheNewerRevision()
    {
        await SucceedAsync(ProposeAsync());
        await EditAsync("As a file\nWith a header");

        Assert.True((await GetProposalAsync()).Proposal!.IsOutdated);
        await AssertRefusedAsync(
            "The item changed since this was proposed. Have it proposed again, on revision 2.", ApproveAsync());

        await SucceedAsync(ProposeAsync());
        var request = _api.Synthesizer.Requests[^1];
        Assert.Equal("As a file", request.BaseRevision.SpecificationMarkdown);
        Assert.Equal("As a file\nWith a header", request.Item.CurrentRevision.SpecificationMarkdown);
        Assert.Equal("CSV", Assert.Single(request.Answers).Answer);
        Assert.Equal(
            (2, false),
            ((await GetProposalAsync()).Proposal!.RevisionNumber, (await GetProposalAsync()).Proposal!.IsOutdated));
        AssertStatus(HttpStatusCode.NoContent, await ApproveAsync());
        AssertDecided(RefinementOutcome.Accepted, approved: 3);
    }

    [Fact]
    public async Task ADecision_FromAStaleCopyOfTheItem_Is409_AndChangesNothing()
    {
        await SucceedAsync(ProposeAsync());
        var stale = (await GetItemAsync()).RowVersion - 1;

        const string reason = "This item was changed since you opened it. Reload the page to continue from there.";
        await AssertRefusedAsync(reason, ApproveAsync(rowVersion: stale));
        await AssertRefusedAsync(reason, NoChangeAsync(rowVersion: stale));

        AssertUndecided();
    }

    [Fact]
    public async Task ARoundDecidedWhileItsRevisionIsProposed_KeepsTheDecision()
    {
        _api.Synthesizer.Synthesize = request =>
        {
            NoChangeAsync().GetAwaiter().GetResult().EnsureSuccessStatusCode();
            return new(Proposal(request), null);
        };

        await AssertRefusedAsync(
            "The round changed while the revision was being proposed. Reload the page to see it.", ProposeAsync());

        AssertDecided(RefinementOutcome.NoChangeNeeded, approved: 1);
        Assert.Null((await GetProposalAsync()).Proposal);
    }

    [Fact]
    public async Task ASynthesisThatFails_Is502WithTheReason_AndKeepsTheProposalBefore()
    {
        await SucceedAsync(ProposeAsync());
        _api.Synthesizer.Synthesize = _ => new(null, "Claude cannot be reached. Try again.");

        var response = await ProposeAsync();

        AssertStatus(HttpStatusCode.BadGateway, response);
        Assert.Equal("Claude cannot be reached. Try again.", await DetailAsync(response));
        Assert.NotNull((await GetProposalAsync()).Proposal);
    }

    [Fact]
    public async Task WithoutAnAnswer_NothingIsProposed_AndWithoutAProposal_NothingIsApproved()
    {
        await AssertRefusedAsync("There is no proposed revision to approve.", ApproveAsync());
        _api.Business(db => db.FormResponses.IgnoreQueryFilters().ExecuteDelete());

        await AssertRefusedAsync("Nobody has answered this round yet.", ProposeAsync());

        Assert.Empty(_api.Synthesizer.Requests);
        AssertUndecided();
    }

    [Fact]
    public async Task Approve_WithInvalidContent_Is400_AndChangesNothing()
    {
        await SucceedAsync(ProposeAsync());

        AssertStatus(HttpStatusCode.BadRequest, await ApproveAsync(criteria: [new(Guid.NewGuid(), "Not the item's")]));
        AssertStatus(HttpStatusCode.BadRequest, await ApproveAsync(criteria: [new(null, "")]));
        AssertStatus(HttpStatusCode.BadRequest, await _pm.PostAsJsonAsync(Round + "/approve", new { RowVersion = 2 }));

        AssertUndecided();
    }

    [Fact]
    public async Task TheItemGoesToDevelop_OnceEveryoneAnswered_AndItsRevisionIsApproved()
    {
        const string noAnswer = "Someone has not answered a clarification round that is still open.";
        const string notApproved = "The current revision is not approved.";
        await SaveDraftAnswerAsync();
        await AssertRefusedAsync($"{noAnswer} {notApproved}", MoveAsync(WorkItemStage.Develop));

        _api.Business(db => db.FormResponses.IgnoreQueryFilters()
            .Where(r => r.FormAssignmentId == _assignmentIds[1]).ExecuteDelete());
        await SucceedAsync(AnswerAsync(_pm, _assignmentIds[1], "PDF"));
        await AssertRefusedAsync(notApproved, MoveAsync(WorkItemStage.Develop));

        await SucceedAsync(ProposeAsync());
        await SucceedAsync(ApproveAsync());
        await EditAsync("Changed after the approval");
        await AssertRefusedAsync(notApproved, MoveAsync(WorkItemStage.Develop));

        // The approval is of a revision, so the edit needs a round of its own.
        await SucceedAsync(_pm.PostAsJsonAsync(
            Item + "/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer])));
        await SucceedAsync(_pm.PostAsJsonAsync(
            Item + "/rounds/2/no-change-needed", new NoChangeNeededRequest((await GetItemAsync()).RowVersion)));
        await SucceedAsync(MoveAsync(WorkItemStage.Develop));
    }

    [Fact]
    public async Task ACancelledForm_IsNotWaitedFor()
    {
        await SaveDraftAnswerAsync();
        await SucceedAsync(_pm.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/assignments/{_assignmentIds[1]}/cancel",
            new CancelAssignmentRequest("Not needed")));

        await AssertRefusedAsync("The current revision is not approved.", MoveAsync(WorkItemStage.Develop));

        var round = Assert.Single((await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!.Rounds);
        Assert.Equal([false, true], round.Recipients.Select(r => r.CancelledAtUtc is not null));
    }

    [Fact]
    public async Task ADecidedRound_WaitsForNobodyAnymore()
    {
        await SucceedAsync(NoChangeAsync());

        await SucceedAsync(MoveAsync(WorkItemStage.Develop));
    }

    [Fact]
    public async Task EveryAction_IsForAPmOrBa()
    {
        await SucceedAsync(ProposeAsync());
        await AssertAllAsync(HttpStatusCode.Forbidden, _developer);
        AssertUndecided();

        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.BA];
            return db.SaveChanges();
        });
        AssertStatus(HttpStatusCode.NoContent, await NoChangeAsync(_developer));
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task ARound_IsHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);
        await SucceedAsync(ProposeAsync());

        await AssertAllAsync(HttpStatusCode.NotFound, outsider);

        AssertUndecided();
    }

    [Fact]
    public async Task ARoundThatIsNotThere_Is404() =>
        AssertStatus(HttpStatusCode.NotFound, await _pm.GetAsync(Item + "/rounds/9/proposal"));

    private string Item => $"api/projects/{_api.ProjectA.Id}/items/1";

    private string Round => Item + "/rounds/1";

    /// <summary>Adds a line and rewords the criterion, both because of the first answer.</summary>
    private static RevisionProposal Proposal(RevisionRequest request)
    {
        var revision = request.Item.CurrentRevision;
        var criterion = revision.AcceptanceCriteria[0];
        AnswerReference[] answers = [request.Answers[0].Reference];
        return new RevisionProposal(
            revision.RevisionNumber,
            "Look",
            [
                new(revision.SpecificationMarkdown, revision.SpecificationMarkdown, []),
                new(null, "In CSV", answers)
            ],
            [new(criterion.Text, "It is a CSV file", answers, criterion.Id)]);
    }

    private Task<HttpResponseMessage> ProposeAsync(HttpClient? client = null) =>
        (client ?? _pm).PostAsync(Round + "/proposal", null);

    private async Task<RoundProposalDto> GetProposalAsync() =>
        (await _pm.GetFromJsonAsync<RoundProposalDto>(Round + "/proposal"))!;

    private async Task<WorkItemDto> GetItemAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;

    /// <summary>Approves what is proposed, but for what is given.</summary>
    private async Task<HttpResponseMessage> ApproveAsync(
        HttpClient? client = null,
        int? rowVersion = null,
        string? specification = null,
        AcceptanceCriterionInput[]? criteria = null)
    {
        var proposal = (await GetProposalAsync()).Proposal;
        return await (client ?? _pm).PostAsJsonAsync(Round + "/approve", new ApproveRevisionRequest(
            rowVersion ?? (await GetItemAsync()).RowVersion,
            specification ?? proposal?.SpecificationMarkdown ?? "",
            criteria ?? proposal?.AcceptanceCriteria.Select(c => new AcceptanceCriterionInput(c.CriterionId, c.After!))
                .ToArray() ?? []));
    }

    private async Task<HttpResponseMessage> NoChangeAsync(HttpClient? client = null, int? rowVersion = null) =>
        await (client ?? _pm).PostAsJsonAsync(
            Round + "/no-change-needed", new NoChangeNeededRequest(rowVersion ?? (await GetItemAsync()).RowVersion));

    private async Task EditAsync(string specification)
    {
        var item = await GetItemAsync();
        await SucceedAsync(_pm.PutAsJsonAsync(Item, new EditWorkItemRequest(
            item.RowVersion, "Export", "", specification,
            item.CurrentRevision.AcceptanceCriteria.Select(c => new AcceptanceCriterionInput(c.Id, c.Text)).ToList())));
    }

    private async Task<HttpResponseMessage> MoveAsync(WorkItemStage to) => await _pm.PostAsJsonAsync(
        Item + "/transition", new TransitionWorkItemRequest((await GetItemAsync()).RowVersion, to, null, null));

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient client, int assignmentId, string answer) =>
        client.PostAsJsonAsync(
            $"api/form-assignments/{assignmentId}/response/submit", new SaveFormResponseRequest(Form(answer), null));

    private Task<HttpResponseMessage> CorrectAsync(string answer) => _pm.PostAsJsonAsync(
        $"api/projects/{_api.ProjectA.Id}/assignments/{_assignmentIds[0]}/corrections",
        new CorrectFormRequest(Form(answer), "They called", null));

    private Task SaveDraftAnswerAsync() => SucceedAsync(_pm.PostAsJsonAsync(
        $"api/form-assignments/{_assignmentIds[1]}/response/save-draft",
        new SaveFormResponseRequest(Form("Not submitted"), null)));

    private static async Task SucceedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task AssertAllAsync(HttpStatusCode expected, HttpClient client)
    {
        AssertStatus(expected, await client.GetAsync(Round + "/proposal"));
        AssertStatus(expected, await ProposeAsync(client));
        AssertStatus(expected, await ApproveAsync(client));
        AssertStatus(expected, await NoChangeAsync(client));
    }

    private static async Task AssertRefusedAsync(string reason, Task<HttpResponseMessage> request)
    {
        var response = await request;
        AssertStatus(HttpStatusCode.Conflict, response);
        Assert.Equal(reason, await DetailAsync(response));
    }

    private void AssertDecided(RefinementOutcome outcome, int approved)
    {
        var round = _api.Business(db =>
            db.RefinementRounds.IgnoreQueryFilters().Include(r => r.ProposedRevision).Single());
        var item = _api.Business(db => db.WorkItems.IgnoreQueryFilters().Single());
        Assert.Equal((outcome, TrackerApiFactory.Pm), (round.Outcome, round.DecidedByUserId));
        Assert.Equal((approved, approved), (item.ApprovedRevisionNumber, item.CurrentRevisionNumber));
        Assert.Equal(
            outcome == RefinementOutcome.NoChangeNeeded ? null : approved, round.ProposedRevision?.RevisionNumber);
    }

    private void AssertUndecided()
    {
        Assert.Null(_api.Business(db => db.RefinementRounds.IgnoreQueryFilters().Single().Outcome));
        var item = _api.Business(db => db.WorkItems.IgnoreQueryFilters().Single());
        Assert.Equal((null, 1), (item.ApprovedRevisionNumber, item.CurrentRevisionNumber));
    }

    private static JsonElement Form(string? answer = null) => JsonSerializer.SerializeToElement(new
    {
        formTitle = "Export",
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, 3).Select(object (n) => new
                {
                    fieldId = $"q{n}",
                    fieldLabel = $"Question {n}",
                    fieldType = "text",
                    value = n == 1 ? answer : null,
                    aboutStep = new { fieldId = "flow", stepId = "list" }
                }).Append(new
                {
                    fieldId = "flow",
                    fieldLabel = "The flow",
                    fieldType = "walkthrough",
                    steps = new[]
                    {
                        new
                        {
                            stepId = "list",
                            title = "The list",
                            image = new { src = "https://example.test/list.png", alt = "A list" }
                        }
                    }
                })
            }
        }
    });

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail;

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);
}
