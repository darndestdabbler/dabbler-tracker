using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>Round 2 of REQ-12, which is at revision 3. Bob answered, Cid did not, and Eve's form was cancelled.</summary>
public sealed class ProposedRevisionPageTests : BunitContext, IAsyncLifetime
{
    private const string Item = "api/projects/7/items/12";
    private const string Round = Item + "/rounds/2";

    private static readonly DateTime Morning = new(2026, 12, 24, 9, 5, 0, DateTimeKind.Utc);
    private static readonly Guid Kept = Guid.NewGuid();
    private static readonly Guid Removed = Guid.NewGuid();
    private static readonly ProposalAnswerDto Csv = new("Bob", "Which format?", "CSV <b>only</b>");

    private static readonly RevisionProposalDto Proposal = new(
        3,
        false,
        "Cid may disagree.",
        [new("As a file", "As a file", []), new("Daily", "As CSV", [Csv]), new(null, "On demand", [Csv])],
        [new("It is a file", "It is a CSV file", [Csv], Kept), new("It is daily", null, [Csv], Removed)],
        "As a file\nAs CSV\nOn demand");

    private readonly FakeTrackerApi _api = new();

    public ProposedRevisionPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();

        _api.Answer("GET " + Item, new WorkItemDto(
            12, "REQ-12", WorkItemType.Requirement, "Export", WorkItemStage.Clarify, null, null, null, 3, [], null, 10, 8,
            new WorkItemRevisionDto(3, "", "As a file\nDaily", [], 10, Morning)));
        AnswerRound();
        Propose(Proposal);
        _api.Answer($"POST {Round}/proposal", status: HttpStatusCode.NoContent);
        _api.Answer($"POST {Round}/approve", status: HttpStatusCode.NoContent);
        _api.Answer($"POST {Round}/no-change-needed", status: HttpStatusCode.NoContent);
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheDiff_ShowsWhatStays_AndEachChangeWithItsAnswers()
    {
        var page = RenderPage();

        Assert.Equal("/projects/7/items/12", page.Find("[data-testid=item]").GetAttribute("href"));
        Assert.Equal(
            "Answered by Bob. Not answered by Cid. The questions were about revision 1 of the item.", Text(page, "about"));
        Assert.Equal("Cid may disagree.", Text(page, "note"));
        Assert.Equal("As a file", page.Find("[data-testid=specification] > .diff-text").TextContent);
        Assert.Equal(["Daily|As CSV", "|On demand"], Changes(page, "specification"));
        Assert.Equal(["It is a file|It is a CSV file", "It is daily|"], Changes(page, "criteria"));
        var answers = page.FindAll("[data-testid=answers] li").Select(answer => answer.TextContent).ToList();
        Assert.Equal(Enumerable.Repeat("Bob on “Which format?”: CSV <b>only</b>", 4), answers);
        Assert.Equal(["Approve", "Edit", "Propose again", "No change needed"], Buttons(page));
    }

    [Fact]
    public void AnAnswerAboutAStep_NamesTheStep()
    {
        Propose(Proposal with { Specification = [new(null, "On demand", [Csv with { Step = "The <list>" }])] });

        var page = RenderPage();

        Assert.Equal(
            "Bob on “Which format?”, about the step “The <list>”: CSV <b>only</b>",
            page.Find("[data-testid=specification] [data-testid=answers] li").TextContent);
    }

    [Fact]
    public async Task Approve_SendsWhatIsShown_OnceConfirmed_AndShowsTheDecision()
    {
        var page = RenderPage();
        AnswerRound(RefinementOutcome.Accepted);

        await DecideAsync(page, "Approve", "revision 4", "Approve revision");

        AssertApproved("As a file\nAs CSV\nOn demand", new AcceptanceCriterionInput(Kept, "It is a CSV file"));
        Assert.Equal("Ann decided this round: the proposal was approved.", Text(page, "decided"));
        Assert.Equal(2, Changes(page, "specification").Count);
        Assert.Empty(Buttons(page));
    }

    [Fact]
    public async Task Edits_AreWhatIsApproved()
    {
        var page = RenderPage();
        await Button(page, "Edit").ClickAsync(new());
        Assert.Equal("As a file\nAs CSV\nOn demand", page.Find("#specification").TextContent);
        page.Find("#specification").Change("As CSV");
        page.Find("button[aria-label='Remove criterion 1']").Click();
        await Button(page, "Add a criterion").ClickAsync(new());
        page.Find("#criterion-1").Change("It opens in Excel");

        await DecideAsync(page, "Approve", "revision 4", "Approve revision");

        AssertApproved("As CSV", new AcceptanceCriterionInput(null, "It opens in Excel"));
    }

    [Fact]
    public async Task DiscardedEdits_AreGone()
    {
        var page = RenderPage();
        await Button(page, "Edit").ClickAsync(new());
        page.Find("#specification").Change("Edited");
        Assert.Equal(["Add a criterion", "Approve", "Discard edits"], Buttons(page).Where(b => b != "Remove"));

        await Button(page, "Discard edits").ClickAsync(new());

        Assert.Equal(2, Changes(page, "specification").Count);
        await Button(page, "Edit").ClickAsync(new());
        Assert.Equal("As a file\nAs CSV\nOn demand", page.Find("#specification").TextContent);
    }

    [Fact]
    public async Task AnApprovalTheApiRefuses_SaysWhy_AndKeepsTheEdits()
    {
        _api.Refuse($"POST {Round}/approve", HttpStatusCode.Conflict, new { detail = "The item was changed." });
        var page = RenderPage();
        await Button(page, "Edit").ClickAsync(new());
        page.Find("#specification").Change("Edited");

        await DecideAsync(page, "Approve", "revision 4", "Approve revision");

        Assert.Equal("The item was changed.", Text(page, "error"));
        Assert.Equal("Edited", page.Find("#specification").TextContent);
    }

    [Fact]
    public async Task Cancelling_DecidesNothing()
    {
        var page = RenderPage();

        await DecideAsync(page, "Approve", "revision 4", "Cancel");
        await DecideAsync(page, "No change needed", "revision 3", "Cancel");

        Assert.DoesNotContain(_api.Requests, request => request.StartsWith("POST"));
    }

    [Fact]
    public async Task NoChangeNeeded_IsRecorded_AlsoWithoutAProposal()
    {
        Propose(null);
        var page = RenderPage();
        Assert.Equal(["Propose with AI", "No change needed"], Buttons(page));
        AnswerRound(RefinementOutcome.NoChangeNeeded);

        await DecideAsync(page, "No change needed", "revision 3", "No change needed");

        Assert.Contains($$"""POST {{Round}}/no-change-needed {"rowVersion":8}""", _api.Requests);
        Assert.Equal("Ann decided this round: no change is needed.", Text(page, "decided"));
    }

    [Fact]
    public async Task ARevision_IsProposedWithAi()
    {
        Propose(null);
        _api.Refuse($"POST {Round}/proposal", HttpStatusCode.BadGateway, new { detail = "There is no API key." });
        var page = RenderPage();

        await Button(page, "Propose with AI").ClickAsync(new());
        Assert.Equal("There is no API key.", Text(page, "error"));

        _api.Answer($"POST {Round}/proposal", status: HttpStatusCode.NoContent);
        Propose(Proposal);
        await Button(page, "Propose with AI").ClickAsync(new());
        Assert.Equal(2, Changes(page, "specification").Count);
        Assert.Empty(page.FindAll("[data-testid=error]"));
    }

    [Fact]
    public void AnOutdatedProposal_CanOnlyBeMadeAgain()
    {
        Propose(Proposal with { RevisionNumber = 2, IsOutdated = true });

        var page = RenderPage();

        Assert.Contains("propose it again on revision 3", Text(page, "outdated"));
        Assert.Equal(["Propose again", "No change needed"], Buttons(page));
    }

    [Fact]
    public void AProposalWithoutAChange_SaysSo_AndIsNotApproved()
    {
        Propose(Proposal with { Specification = [new("As a file", "As a file", [])], AcceptanceCriteria = [] });

        var page = RenderPage();

        Assert.Equal("The answers ask for no change to the item.", Text(page, "no-changes"));
        Assert.Equal(["Edit", "Propose again", "No change needed"], Buttons(page));
    }

    [Fact]
    public void BeforeAnyoneAnswered_NothingCanBeProposed()
    {
        Propose(null);
        AnswerRound(answeredAt: null);

        var page = RenderPage();

        Assert.Contains("Nobody has answered yet", page.Markup);
        Assert.Equal(["No change needed"], Buttons(page));
    }

    [Fact]
    public void ARoundTheApiRefuses_ShowsOnlyTheReason()
    {
        _api.Refuse($"GET {Round}/proposal", HttpStatusCode.Forbidden, new { detail = "Only a PM or BA." });

        var page = RenderPage();

        Assert.Equal("Only a PM or BA.", Text(page, "error"));
        Assert.Empty(page.FindAll("[data-testid=about], button"));
    }

    private IRenderedComponent<ProposedRevisionPage> RenderPage() => Render<ProposedRevisionPage>(parameters =>
        parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, 12).Add(p => p.RoundNumber, 2));

    private void Propose(RevisionProposalDto? proposal) =>
        _api.Answer($"GET {Round}/proposal", new RoundProposalDto(proposal));

    private void AnswerRound(RefinementOutcome? outcome = null) => AnswerRound(Morning, outcome);

    private void AnswerRound(DateTime? answeredAt, RefinementOutcome? outcome = null) => _api.Answer(
        $"GET {Item}/rounds",
        new RefinementRoundsDto(
            [
                new(2, 1, null, "Ann", Morning, [new("Bob", Morning, answeredAt), new("Cid", Morning, null), new("Eve", Morning, null, Morning)], outcome,
                    outcome is null ? null : "Ann", outcome is null ? null : Morning)
            ],
            true));

    private async Task DecideAsync(
        IRenderedComponent<ProposedRevisionPage> page, string button, string says, string answer)
    {
        var dialogs = Render<MudDialogProvider>();
        var deciding = Button(page, button).ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        Assert.Contains(says, dialogs.Find(".mud-dialog").TextContent);
        await Button(dialogs, answer).ClickAsync(new());
        await deciding;
    }

    private void AssertApproved(string specification, params AcceptanceCriterionInput[] criteria)
    {
        var sent = Assert.Single(_api.Requests, request => request.StartsWith("POST"));
        Assert.StartsWith($"POST {Round}/approve ", sent);
        var body = JsonSerializer.Deserialize<ApproveRevisionRequest>(sent[sent.IndexOf('{')..], JsonSerializerOptions.Web)!;
        Assert.Equal((8, specification), (body.RowVersion, body.SpecificationMarkdown));
        Assert.Equal(criteria, body.AcceptanceCriteria);
    }

    /// <summary>Each change as "before|after".</summary>
    private static List<string> Changes(IRenderedComponent<ProposedRevisionPage> page, string testId) =>
        page.FindAll($"[data-testid={testId}] [data-testid=change]")
            .Select(change => $"{change.QuerySelector("del")?.TextContent}|{change.QuerySelector("ins")?.TextContent}")
            .ToList();

    private static List<string> Buttons(IRenderedComponent<ProposedRevisionPage> page) =>
        page.FindAll("button").Select(button => button.TextContent.Trim()).ToList();

    private static IElement Button<T>(IRenderedComponent<T> component, string text) where T : IComponent =>
        component.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static string Text(IRenderedComponent<ProposedRevisionPage> page, string testId) => string.Join(
        ' ', page.Find($"[data-testid={testId}]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
