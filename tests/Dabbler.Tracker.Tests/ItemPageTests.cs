using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Dabbler.Tracker.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ItemPageTests : BunitContext, IAsyncLifetime
{
    private static readonly DateTime Morning = new(2026, 12, 24, 9, 5, 0, DateTimeKind.Utc);

    private static readonly WorkItemDto Requirement = new(
        12, "REQ-12", WorkItemType.Requirement, "Export", WorkItemStage.Clarify, null, null, null, 3,
        ["ui", "export"], null, 10, 4,
        new WorkItemRevisionDto(
            2,
            "Save the list as a file",
            "## Why\n\n**All** rows <script>alert(1)</script>",
            [new(Guid.NewGuid(), "Opens in Excel"), new(Guid.NewGuid(), "Has a header")],
            10,
            Morning));

    private const string Rounds = "api/projects/7/items/12/rounds";
    private const string Comments = "api/projects/7/items/12/comments";

    private readonly FakeTrackerApi _api = new();
    private readonly List<AttachmentDto> _attachments = [];
    private readonly List<RefinementRoundDto> _rounds = [];
    private readonly List<ItemTaskDto> _tasks = [];

    // What the person may do on the item: nothing, unless a test says otherwise.
    private WorkItemActionsDto _actions = new(false, [], false, false, false, false, false);

    public ItemPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton<MarkdownService>();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();

        _api.Answer("GET api/projects/7/members", new List<ProjectMemberDto>
        {
            new(10, "Ann", "ann@example.test", [ProjectRole.PM]),
            new(11, "Bob", "bob@example.test", [ProjectRole.Developer])
        });
        _api.Answer("GET api/projects/7", new ProjectDto(7, "Website", false, [ProjectRole.PM], [ProjectRole.PM], false));
        _api.Answer("POST " + Comments, new AddedCommentDto(5));
    }

    private List<string> Changes => _api.Requests.Where(request => !request.StartsWith("GET")).ToList();

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheItem_IsShown_WithItsTagsAndCurrentRevision()
    {
        var page = RenderPage(Requirement);

        Assert.Equal("REQ-12 Export", page.Find("h1").TextContent);
        Assert.Equal("Requirement · Clarify · Priority 3", Text(page, "facts"));
        Assert.Equal(["ui", "export"], page.FindAll("[data-testid=tag]").Select(tag => tag.TextContent.Trim()));
        Assert.Equal("Save the list as a file", Text(page, "summary"));
        Assert.Equal(
            ["Opens in Excel", "Has a header"],
            page.FindAll("[data-testid=criteria] li").Select(criterion => criterion.TextContent));
        Assert.Equal("Revision 2, 24 Dec 2026, 09:05 UTC", Text(page, "revision"));
        Assert.Empty(page.FindAll("[data-testid=blocked], [data-testid=deferred], [data-testid=parent]"));
    }

    [Fact]
    public void AnInferredRequirement_SaysWhetherItIsVerified_AndWhereItWasReadFrom()
    {
        var page = RenderPage(Requirement with
        {
            Stage = WorkItemStage.Done,
            Origin = RequirementOrigin.Inferred,
            Verification = RequirementVerification.NotYetVerified,
            Evidence = [new("src/Export.cs", "The <b>writer</b>"), new("tests/ExportTests.cs", "")]
        });

        Assert.Equal("Requirement · Done · Priority 3 · Inferred, not yet verified", Text(page, "facts"));
        Assert.Equal(
            ["src/Export.cs: The <b>writer</b>", "tests/ExportTests.cs"],
            page.FindAll("[data-testid=evidence] li").Select(evidence => evidence.TextContent));
    }

    [Fact]
    public void AStatedRequirement_SaysSo_AndHasNoEvidence()
    {
        var page = RenderPage(Requirement with { Origin = RequirementOrigin.Stated });

        Assert.Equal("Requirement · Clarify · Priority 3 · Stated", Text(page, "facts"));
        Assert.Empty(page.FindAll("[data-testid=evidence]"));
    }

    [Fact]
    public void TheSpecification_IsRenderedAsMarkdown_WithoutRawHtml()
    {
        var specification = RenderPage(Requirement).Find("[data-testid=specification]");

        Assert.Equal("Why", specification.QuerySelector("h2")!.TextContent);
        Assert.Equal("All", specification.QuerySelector("strong")!.TextContent);
        Assert.Null(specification.QuerySelector("script"));
    }

    [Fact]
    public void TheTimeline_SaysWhoDidWhat_WhenAndWhy()
    {
        var page = RenderPage(
            Requirement,
            new(TimelineEntryKind.Created, 10, "Ann", Morning, null, null, null, null),
            new(TimelineEntryKind.Transitioned, 11, "Bob", Morning.AddHours(1), "Asked for often",
                WorkItemStage.Backlog, WorkItemStage.Clarify, null));

        Assert.Equal(
            [
                "Created|Ann|24 Dec 2026, 09:05 UTC||",
                "Transitioned|Bob|24 Dec 2026, 10:05 UTC|from Backlog to Clarify|Asked for often"
            ],
            Timeline(page));
    }

    [Fact]
    public void TheTimeline_ShowsACorrection_WithWhatChanged_AndTheAnswersBeforeIt()
    {
        var page = RenderPage(Requirement, new TimelineEntryDto(
            TimelineEntryKind.AnswersCorrected, 10, "Ann", Morning, "Bob called", null, null, null,
            new("Export questions", "Bob",
            [
                new("Which format?", "The list", "CSV", "JSON"),
                new("How often?", null, "Daily", "Daily"),
                new("For whom?", null, null, "Sales")
            ])));

        Assert.Equal(
            ["AnswersCorrected|Ann|24 Dec 2026, 09:05 UTC|what Bob answered in “Export questions”|Bob called"],
            Timeline(page));
        var changed = page.Find("[data-testid=corrected]");
        Assert.Equal(
            ["Which format? (about the step “The list”)", "For whom?"],
            changed.QuerySelectorAll("dt").Select(question => question.TextContent));
        Assert.Equal(["CSV"], changed.QuerySelectorAll("del").Select(before => before.TextContent));
        Assert.Equal(["JSON", "Sales"], changed.QuerySelectorAll("ins").Select(after => after.TextContent));
        Assert.Equal(
            ["CSV", "Daily"],
            page.FindAll("[data-testid=answers-before] dd").Select(before => before.TextContent));
    }

    [Fact]
    public void TheTimeline_ShowsCommentsAmongTheEvents_AndWhetherAQuestionIsAnswered()
    {
        var page = RenderPage(
            Requirement,
            Said(TimelineEntryKind.Comment, "Ann", new(1, "Looks good", Morning, null, null, null, false, [])),
            Said(TimelineEntryKind.Question, "Ann", new(2, "Which one?", null, "Bob", Morning, null, false, [])),
            Said(TimelineEntryKind.Answer, "Bob", new(3, "The second", null, null, null, 2, false, [])),
            Said(TimelineEntryKind.Question, "Bob", new(4, "And now?", Morning, "Ann", null, null, false, [])));

        Assert.Equal(
            [
                "Comment|Ann|24 Dec 2026, 09:05 UTC|edited|Looks good",
                "Question|Ann|24 Dec 2026, 09:05 UTC|to Bob, answered|Which one?",
                "Answer|Bob|24 Dec 2026, 09:05 UTC||The second",
                "Question|Bob|24 Dec 2026, 09:05 UTC|to Ann, not answered yet, edited|And now?"
            ],
            Timeline(page));
        Assert.Equal(
            "/projects/7/items/12#comment-2", page.Find("[data-testid=replies-to]").GetAttribute("href"));
        Assert.Contains("Which one?", page.Find("#comment-2").TextContent);
    }

    [Fact]
    public void AComment_IsRenderedAsMarkdown_WithoutRawHtml_AndLinksToItsFiles()
    {
        var page = RenderPage(Requirement, Said(TimelineEntryKind.Comment, "Ann", new(
            1, "**All** rows <script>alert(1)</script>", null, null, null, null, false,
            [new(6, "screen.png", "image/png", 1025, "")])));

        var comment = page.Find("[data-testid=timeline] li");
        Assert.Equal("All", comment.QuerySelector("strong:not([data-testid])")!.TextContent);
        Assert.Null(comment.QuerySelector("script"));
        Assert.Equal(
            "/projects/7/items/12/attachments/6",
            comment.QuerySelector("[data-testid=attachments] a")!.GetAttribute("href"));
    }

    [Fact]
    public void TheRounds_SayWhoWasAsked_WhoAnswered_AndWhatWasDecided()
    {
        _rounds.Add(new(
            1, 1, null, "Ann", Morning,
            [new("Bob", Morning, Morning.AddHours(1)), new("Cid", Morning, null), new("Eve", Morning, null, Morning.AddHours(1))],
            RefinementOutcome.AcceptedWithEdits, "Dee", Morning.AddHours(2)));
        _rounds.Add(OpenRound(2) with { Reason = "New scope" });

        var page = RenderPage(Requirement with { Stage = WorkItemStage.Develop });

        Assert.Equal(
            [
                "Round 1, on revision 1|Accepted with edits|Requested by Ann, 24 Dec 2026, 09:05 UTC|"
                    + "|Decided by Dee, 24 Dec 2026, 11:05 UTC",
                "Round 2, on revision 2|Open|Requested by Ann, 24 Dec 2026, 09:05 UTC|Reason: New scope|"
            ],
            page.FindAll("[data-testid=rounds] > li").Select(round => string.Join('|',
                new[] { "round-title", "outcome", "requested", "round-reason", "decided" }
                    .Select(part => round.QuerySelector($"[data-testid={part}]")?.TextContent.Trim()))));
        Assert.Equal(
            [
                "Bob: answered 24 Dec 2026, 10:05 UTC",
                "Cid: sent 24 Dec 2026, 09:05 UTC, not answered yet",
                "Eve: cancelled 24 Dec 2026, 10:05 UTC",
                "Bob: not sent yet"
            ],
            page.FindAll("[data-testid=recipients] li").Select(recipient => recipient.TextContent));
        // Only an item that is in Clarify gets another round.
        Assert.Empty(page.FindAll("[data-testid=request-clarification], [data-testid=round-cap]"));
    }

    [Fact]
    public void Clarification_IsRequested_OfThePeopleChosen()
    {
        _api.Answer("POST " + Rounds, status: HttpStatusCode.NoContent);
        var page = RenderPage(Requirement);
        Assert.Empty(page.FindAll("[data-testid=rounds], [data-testid=round-cap], #round-reason"));
        Assert.True(Button(page, "Request clarification").HasAttribute("disabled"));
        page.FindAll("[data-testid=request-clarification] input[type=checkbox]")[1].Change(true);
        _rounds.Add(OpenRound(1));

        page.Find("[data-testid=request-clarification]").Submit();

        Assert.Equal($$"""POST {{Rounds}} {"recipientUserIds":[11],"reason":null}""", Assert.Single(Changes));
        Assert.Single(page.FindAll("[data-testid=rounds] > li"));
        Assert.True(Button(page, "Request clarification").HasAttribute("disabled"));
    }

    [Fact]
    public void AThirdRound_IsWarnedAbout_AndAsksForAReason()
    {
        _rounds.AddRange([OpenRound(1), OpenRound(2)]);
        _api.Answer("POST " + Rounds, status: HttpStatusCode.NoContent);
        var page = RenderPage(Requirement);
        Assert.Contains("needs a live conversation", Text(page, "round-cap"));
        page.FindAll("[data-testid=request-clarification] input[type=checkbox]")[0].Change(true);
        Assert.True(Button(page, "Request clarification").HasAttribute("disabled"));

        page.Find("#round-reason").Input("New scope");
        page.Find("[data-testid=request-clarification]").Submit();

        Assert.Equal($$"""POST {{Rounds}} {"recipientUserIds":[10],"reason":"New scope"}""", Assert.Single(Changes));
    }

    [Fact]
    public void ARoundTheApiRefuses_SaysWhy_AndKeepsWhoWasChosen()
    {
        _api.Refuse("POST " + Rounds, HttpStatusCode.Conflict, new { detail = "Not in Clarify." });
        var page = RenderPage(Requirement);
        page.FindAll("[data-testid=request-clarification] input[type=checkbox]")[1].Change(true);

        page.Find("[data-testid=request-clarification]").Submit();

        Assert.Equal("Not in Clarify.", Text(page, "rounds-error"));
        Assert.False(Button(page, "Request clarification").HasAttribute("disabled"));
    }

    [Fact]
    public void OnlyARoundWhoseFormIsNotSent_LinksToItsReview()
    {
        _rounds.Add(OpenRound(1) with { Recipients = [new("Bob", Morning, null), new("Cid", Morning, null)] });
        _rounds.Add(OpenRound(2) with { Outcome = RefinementOutcome.Abandoned });
        _rounds.Add(OpenRound(3));

        var page = RenderPage(Requirement);

        Assert.Equal(
            "/projects/7/items/12/rounds/3/draft",
            Assert.Single(page.FindAll("[data-testid=review]")).GetAttribute("href"));
    }

    [Theory]
    [InlineData(ProjectRole.BA, 1)]
    [InlineData(ProjectRole.Developer, 0)]
    public void ARoundThatDabblerOpenedInDevelop_LinksToItsReview_ForAPmOrBa(ProjectRole role, int links)
    {
        ActAs(role);
        _rounds.Add(OpenRound(1));

        var page = RenderPage(Requirement with { Stage = WorkItemStage.Develop });

        Assert.Equal(links, page.FindAll("[data-testid=review]").Count);
        Assert.Empty(page.FindAll("[data-testid=request-clarification]"));
    }

    [Fact]
    public void ARoundThatWasSent_LinksToItsProposal_UntilItEndsWithoutOne()
    {
        List<RoundRecipientDto> sent = [new("Bob", Morning, null)];
        _rounds.Add(OpenRound(1) with { Recipients = sent, Outcome = RefinementOutcome.AcceptedWithEdits });
        _rounds.Add(OpenRound(2) with { Recipients = sent, Outcome = RefinementOutcome.NoChangeNeeded });
        _rounds.Add(OpenRound(3) with { Recipients = sent });
        _rounds.Add(OpenRound(4));

        var page = RenderPage(Requirement);

        Assert.Equal(
            [
                ("/projects/7/items/12/rounds/1/proposal", "See what was proposed"),
                ("/projects/7/items/12/rounds/3/proposal", "Propose a revision and decide")
            ],
            page.FindAll("[data-testid=proposal]").Select(link => (link.GetAttribute("href"), link.TextContent.Trim())));
    }

    [Fact]
    public void ADeveloper_SeesTheRounds_ButCannotOpenOne()
    {
        ActAs(ProjectRole.Developer);
        _rounds.Add(OpenRound(1));
        _rounds.Add(OpenRound(2) with { Recipients = [new("Bob", Morning, Morning)] });

        var page = RenderPage(Requirement);

        Assert.Equal(2, page.FindAll("[data-testid=rounds] > li").Count);
        Assert.Empty(page.FindAll(
            "[data-testid=request-clarification], [data-testid=review], [data-testid=proposal]"));
    }

    [Fact]
    public void ADeveloperWhoServesAsPm_CanOpenARound()
    {
        _api.Answer("GET api/projects/7", new ProjectDto(
            7, "Website", false, [ProjectRole.Developer], [ProjectRole.PM, ProjectRole.Developer], true));

        Assert.Single(RenderPage(Requirement).FindAll("[data-testid=request-clarification]"));
    }

    [Theory]
    [InlineData(ProjectRole.PM)]
    [InlineData(ProjectRole.BA)]
    public async Task Approve_InBacklog_SendsTheRowVersion_AndThenSaysThatItIsApproved(ProjectRole actingRole)
    {
        ActAs(actingRole);
        var item = Requirement with { Stage = WorkItemStage.Backlog };
        var page = RenderPage(item);
        _api.Answer("POST api/projects/7/items/12/approve", item with { IsApproved = true });
        Answer(item with { IsApproved = true });

        await Button(page, "Approve").ClickAsync(new());

        Assert.Equal("POST api/projects/7/items/12/approve {\"rowVersion\":4}", Assert.Single(Changes));
        Assert.Contains("Revision 2 is approved", Text(page, "approval"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Approve");
    }

    [Fact]
    public async Task Approve_WhenRefused_ShowsTheReason_AndKeepsTheItem()
    {
        _api.Refuse("POST api/projects/7/items/12/approve", HttpStatusCode.Conflict, new { detail = "It was changed." });
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Backlog });

        await Button(page, "Approve").ClickAsync(new());

        Assert.Equal("It was changed.", Text(page, "approval-error"));
        Assert.Equal("REQ-12 Export", page.Find("h1").TextContent);
    }

    [Fact]
    public void WithoutACriterion_ThePageSaysWhatApprovalNeeds()
    {
        var page = RenderPage(Requirement with
        {
            Stage = WorkItemStage.Backlog,
            CurrentRevision = Requirement.CurrentRevision with { AcceptanceCriteria = [] }
        });

        Assert.Contains("no acceptance criterion yet", Text(page, "approval"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Approve");
    }

    [Theory]
    [InlineData(WorkItemStage.Clarify, WorkItemType.Issue, ProjectRole.PM)]
    [InlineData(WorkItemStage.Backlog, WorkItemType.Task, ProjectRole.PM)]
    [InlineData(WorkItemStage.Backlog, WorkItemType.Issue, ProjectRole.Developer)]
    public void Approval_IsOffered_OnlyInBacklog_NotForATask_AndToAPmOrBa(
        WorkItemStage stage, WorkItemType type, ProjectRole actingRole)
    {
        ActAs(actingRole);

        Assert.Empty(RenderPage(Requirement with { Stage = stage, Type = type }).FindAll("[data-testid=approval]"));
    }

    [Fact]
    public void SomeoneWhoMayNotEdit_IsOfferedNeitherEditNorTags()
    {
        var page = RenderPage(Requirement);

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() is "Edit" or "Edit tags");
    }

    [Fact]
    public async Task Edit_SavesTheNextRevision_WithTheIdsOfTheCriteriaThatStay()
    {
        _actions = _actions with { CanEdit = true };
        var page = RenderPage(Requirement);
        _api.Answer("PUT api/projects/7/items/12", Requirement);
        await Button(page, "Edit").ClickAsync(new());
        Assert.Empty(page.FindAll("[data-testid=criteria]"));

        page.Find("#item-title").Input("Export all");
        page.Find("#item-summary").Change("As a file");
        page.Find("#item-specification").Change("As CSV");
        page.Find("#item-criterion-1").Change("Opens in Calc");
        await page.Find("[aria-label='Remove criterion 2']").ClickAsync(new());
        await Button(page, "Add a criterion").ClickAsync(new());
        page.Find("#item-criterion-2").Change("Has every row");
        Answer(Requirement with { Title = "Export all" });
        page.Find("[data-testid=item-editor]").Submit();

        var kept = Requirement.CurrentRevision.AcceptanceCriteria[0].Id;
        Assert.Equal(
            "PUT api/projects/7/items/12 {\"rowVersion\":4,\"title\":\"Export all\",\"summary\":\"As a file\","
                + "\"specificationMarkdown\":\"As CSV\",\"acceptanceCriteria\":["
                + $"{{\"id\":\"{kept}\",\"text\":\"Opens in Calc\"}},{{\"id\":null,\"text\":\"Has every row\"}}]}}",
            Assert.Single(Changes));
        Assert.Empty(page.FindAll("[data-testid=item-editor]"));
        Assert.Equal("REQ-12 Export all", page.Find("h1").TextContent);
    }

    [Fact]
    public async Task AnEditTheApiRefuses_KeepsWhatWasWritten_AndTheCopyItWasMadeFrom()
    {
        _actions = _actions with { CanEdit = true };
        var page = RenderPage(Requirement);
        _api.Refuse("PUT api/projects/7/items/12", HttpStatusCode.Conflict, new { detail = "It was changed." });
        await Button(page, "Edit").ClickAsync(new());
        page.Find("#item-title").Input("Export all");

        // A comment has the page read the item again, which someone changed meanwhile.
        Answer(Requirement with { RowVersion = 9 });
        page.Find("#comment").Input("Looks good");
        page.Find("[data-testid=comment-form]").Submit();
        page.Find("[data-testid=item-editor]").Submit();

        Assert.Contains("\"rowVersion\":4,", Changes[^1]);
        Assert.Equal("It was changed.", Text(page, "edit-error"));
        Assert.Equal("Export all", page.Find("#item-title").GetAttribute("value"));

        await Button(page, "Discard edits").ClickAsync(new());
        Assert.Empty(page.FindAll("[data-testid=item-editor]"));
    }

    [Fact]
    public async Task TheTags_AreSetTogether_AndARefusalKeepsWhatWasWritten()
    {
        _actions = _actions with { CanEdit = true };
        var page = RenderPage(Requirement);
        _api.Refuse("PUT api/projects/7/items/12/tags", HttpStatusCode.Conflict, new { detail = "It was changed." });
        await Button(page, "Edit tags").ClickAsync(new());
        Assert.Equal("ui, export", page.Find("#item-tags").GetAttribute("value"));

        page.Find("#item-tags").Change("ui, , csv");
        page.Find("[data-testid=tags-form]").Submit();
        Assert.Equal("It was changed.", Text(page, "tags-error"));
        Assert.Equal("ui, , csv", page.Find("#item-tags").GetAttribute("value"));

        _api.Answer("PUT api/projects/7/items/12/tags", Requirement);
        Answer(Requirement with { Tags = ["ui", "csv"] });
        page.Find("[data-testid=tags-form]").Submit();

        Assert.Equal("PUT api/projects/7/items/12/tags {\"rowVersion\":4,\"tags\":[\"ui\",\"csv\"]}", Changes[^1]);
        Assert.Equal(["ui", "csv"], page.FindAll("[data-testid=tag]").Select(tag => tag.TextContent.Trim()));
    }

    [Fact]
    public void TheAssigneeAndTheDueDate_AreShown_AndOverdueIsSaidInWords()
    {
        var page = RenderPage(Requirement);
        Assert.Equal("Not assigned", Text(page, "assignee"));
        Assert.Empty(page.FindAll("[data-testid=due], [data-testid=overdue]"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Set assignee and due date");

        page = RenderPage(Requirement with { Assignee = new(11, "Bob"), DueDate = new(2027, 1, 8) });
        Assert.Equal("Assigned to Bob", Text(page, "assignee"));
        Assert.Equal("Due 8 Jan 2027", Text(page, "due"));
        Assert.Empty(page.FindAll("[data-testid=overdue]"));

        page = RenderPage(Requirement with { DueDate = new(2026, 1, 8), IsOverdue = true });
        Assert.Equal("Overdue", Text(page, "overdue"));
    }

    [Fact]
    public async Task TheAssigneeAndTheDueDate_AreSetTogether_AndARefusalKeepsWhatWasChosen()
    {
        const string assignment = "PUT api/projects/7/items/12/assignment";
        _actions = _actions with { CanAssign = true };
        var page = RenderPage(Requirement with { Assignee = new(10, "Ann"), DueDate = new(2027, 1, 8) });
        _api.Refuse(assignment, HttpStatusCode.Conflict, new { detail = "It was changed." });
        await Button(page, "Set assignee and due date").ClickAsync(new());
        var assignee = page.FindComponents<MudSelect<int?>>().Single(select => select.Instance.Label == "Assignee");
        Assert.Equal("Ann", assignee.Find("input").GetAttribute("value"));
        Assert.Equal("2027-01-08", page.Find("#due-date-12").GetAttribute("value"));

        await page.InvokeAsync(() => assignee.Instance.ValueChanged.InvokeAsync(11));
        page.Find("#due-date-12").Change("2027-02-01");
        page.Find("[data-testid=assignment-form]").Submit();
        Assert.Equal("It was changed.", Text(page, "assignment-error"));
        Assert.Equal("2027-02-01", page.Find("#due-date-12").GetAttribute("value"));

        _api.Answer(assignment, Requirement);
        Answer(Requirement with { Assignee = new(11, "Bob"), DueDate = new(2027, 2, 1) });
        page.Find("[data-testid=assignment-form]").Submit();

        Assert.Equal(assignment + " {\"rowVersion\":4,\"assigneeUserId\":11,\"dueDate\":\"2027-02-01\"}", Changes[^1]);
        Assert.Equal("Assigned to Bob", Text(page, "assignee"));

        await Button(page, "Set assignee and due date").ClickAsync(new());
        assignee = page.FindComponents<MudSelect<int?>>().Single(select => select.Instance.Label == "Assignee");
        await page.InvokeAsync(() => assignee.Instance.ValueChanged.InvokeAsync(null));
        page.Find("#due-date-12").Change("");
        page.Find("[data-testid=assignment-form]").Submit();

        Assert.Equal(assignment + " {\"rowVersion\":4,\"assigneeUserId\":null,\"dueDate\":null}", Changes[^1]);
    }

    [Fact]
    public void TheTimeline_SaysWhoWasAssigned_AndWhatTheDueDateBecame()
    {
        var page = RenderPage(
            Requirement,
            new(TimelineEntryKind.Assigned, 10, "Ann", Morning, null, null, null, null, AssigneeName: "Bob"),
            new(TimelineEntryKind.DueDateChanged, 10, "Ann", Morning, "8 Jan 2027", null, null, null),
            new(TimelineEntryKind.Unassigned, 10, "Ann", Morning, null, null, null, null, AssigneeName: "Bob"));

        Assert.Equal(
            [
                "Assigned|Ann|24 Dec 2026, 09:05 UTC|to Bob|",
                "DueDateChanged|Ann|24 Dec 2026, 09:05 UTC||8 Jan 2027",
                "Unassigned|Ann|24 Dec 2026, 09:05 UTC|from Bob|"
            ],
            Timeline(page));
    }

    [Fact]
    public void OnlyTheMovesTheApiAllows_AreShown()
    {
        Assert.Empty(RenderPage(Requirement).FindAll("[data-testid=moves]"));

        _actions = new(true, [new(WorkItemStage.Develop, true), new(WorkItemStage.Closed, false)], true, false, true, false, false);
        Assert.Equal(["Move to Develop", "Close", "Block", "Defer"], MoveButtons(RenderPage(Requirement)));

        _actions = new(false, [], false, true, false, true, false);
        Assert.Equal(["Unblock", "Resume"], MoveButtons(RenderPage(Requirement)));
    }

    [Fact]
    public async Task AMoveWithoutAReason_IsMadeAtOnce_AndThenTheRoundsCanBeOpened()
    {
        _actions = _actions with { Moves = [new(WorkItemStage.Clarify, false)] };
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Backlog });
        _api.Answer("POST api/projects/7/items/12/transition", Requirement);
        _actions = _actions with { Moves = [] };
        Answer(Requirement);

        await Button(page, "Move to Clarify").ClickAsync(new());

        Assert.Equal(
            "POST api/projects/7/items/12/transition {\"rowVersion\":4,\"to\":\"Clarify\",\"resolution\":null,\"reason\":null}",
            Assert.Single(Changes));
        Assert.StartsWith("Requirement · Clarify", Text(page, "facts"));
        Assert.Empty(page.FindAll("[data-testid=moves]"));
        // The people to ask are there, though the page was opened in Backlog.
        Assert.Equal(2, page.FindAll("[data-testid=request-clarification] input[type=checkbox]").Count);
    }

    [Fact]
    public async Task AMoveThatNeedsAReason_AsksForIt_AndCanBeCalledOff()
    {
        _actions = _actions with { Moves = [new(WorkItemStage.Clarify, true)] };
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Develop });
        _api.Answer("POST api/projects/7/items/12/transition", Requirement);

        await Button(page, "Move to Clarify").ClickAsync(new());
        Assert.True(Button(page, "Confirm").HasAttribute("disabled"));
        await Button(page, "Cancel").ClickAsync(new());
        Assert.Empty(page.FindAll("[data-testid=move-form]"));

        await Button(page, "Move to Clarify").ClickAsync(new());
        page.Find("#move-reason").Input("A gap");
        page.Find("[data-testid=move-form]").Submit();

        Assert.EndsWith("\"to\":\"Clarify\",\"resolution\":null,\"reason\":\"A gap\"}", Assert.Single(Changes));
        Assert.Empty(page.FindAll("[data-testid=move-form]"));
    }

    [Fact]
    public async Task AMoveThatAGateRefuses_SaysWhatTheGateWants_InTheApisWords()
    {
        _actions = _actions with { Moves = [new(WorkItemStage.Verify, false)] };
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Develop });
        _api.Refuse(
            "POST api/projects/7/items/12/transition", HttpStatusCode.Conflict,
            new { detail = "No test deployment carries the item since it last went to Develop." });

        await Button(page, "Move to Verify").ClickAsync(new());

        Assert.Equal("No test deployment carries the item since it last went to Develop.", Text(page, "move-error"));
        Assert.Equal(["Move to Verify"], MoveButtons(page));
    }

    [Fact]
    public async Task Close_AsksForTheResolution_AndTakesAReason()
    {
        _actions = _actions with { Moves = [new(WorkItemStage.Closed, false)] };
        var page = RenderPage(Requirement);
        _api.Answer("POST api/projects/7/items/12/transition", Requirement);
        await Button(page, "Close").ClickAsync(new());
        page.Find("#move-reason").Input("Too costly");
        Assert.True(Button(page, "Confirm").HasAttribute("disabled"));

        var resolution = page.FindComponent<MudSelect<WorkItemResolution?>>();
        await page.InvokeAsync(() => resolution.Instance.ValueChanged.InvokeAsync(WorkItemResolution.WontDo));
        page.Find("[data-testid=move-form]").Submit();

        Assert.Equal(
            "POST api/projects/7/items/12/transition "
                + "{\"rowVersion\":4,\"to\":\"Closed\",\"resolution\":\"WontDo\",\"reason\":\"Too costly\"}",
            Assert.Single(Changes));
    }

    [Theory]
    [InlineData("Block", "block", true)]
    [InlineData("Defer", "defer", true)]
    [InlineData("Unblock", "unblock", false)]
    [InlineData("Resume", "resume", false)]
    public async Task AFlag_IsSetWithAReason_AndLiftedWithOrWithoutOne(string button, string action, bool needsReason)
    {
        _actions = new(false, [], button == "Block", button == "Unblock", button == "Defer", button == "Resume", false);
        var page = RenderPage(Requirement);
        _api.Answer($"POST api/projects/7/items/12/{action}", Requirement);

        await Button(page, button).ClickAsync(new());
        Assert.Equal(needsReason, Button(page, "Confirm").HasAttribute("disabled"));
        if (needsReason)
        {
            page.Find("#move-reason").Input("No key");
        }
        page.Find("[data-testid=move-form]").Submit();

        Assert.Equal(
            $"POST api/projects/7/items/12/{action} {{\"rowVersion\":4,\"reason\":{(needsReason ? "\"No key\"" : "null")}}}",
            Assert.Single(Changes));
    }

    [Fact]
    public async Task WhileTheItemIsEdited_ItIsNotMoved()
    {
        _actions = _actions with { CanEdit = true, CanBlock = true };
        var page = RenderPage(Requirement);

        await Button(page, "Edit").ClickAsync(new());
        Assert.Empty(page.FindAll("[data-testid=moves]"));
        await Button(page, "Discard edits").ClickAsync(new());
        Assert.Equal(["Block"], MoveButtons(page));
    }

    [Fact]
    public void AnItemThePersonMayNotDelete_HasNoDeleteButton()
    {
        _actions = _actions with { CanEdit = true };

        Assert.DoesNotContain(RenderPage(Requirement).FindAll("button"), button => button.TextContent.Trim() == "Delete");
    }

    [Theory]
    [InlineData("Delete", true)]
    [InlineData("Cancel", false)]
    public async Task ADraft_IsDeleted_OnlyOnceConfirmed_AndThenTheBoardIsShown(string answer, bool deletes)
    {
        _api.Answer("DELETE api/projects/7/items/12", status: HttpStatusCode.NoContent);

        await DeleteAsync(answer);

        Assert.Equal(deletes ? ["DELETE api/projects/7/items/12?rowVersion=4"] : [], Changes);
        Assert.Equal(
            deletes,
            Services.GetRequiredService<NavigationManager>().Uri.EndsWith("/projects/7/board"));
    }

    [Fact]
    public async Task ADeletionTheApiRefuses_SaysWhy_AndStaysOnTheItem()
    {
        _api.Refuse("DELETE api/projects/7/items/12", HttpStatusCode.Conflict, new { detail = "REQ-12 has tasks, so it is kept." });

        var page = await DeleteAsync("Delete");

        Assert.Equal("REQ-12 has tasks, so it is kept.", Text(page, "delete-error"));
        Assert.DoesNotContain("board", Services.GetRequiredService<NavigationManager>().Uri);
    }

    /// <summary>Chooses Delete on a draft's page, and then the answer in the dialog.</summary>
    private async Task<IRenderedComponent<ItemPage>> DeleteAsync(string answer)
    {
        _actions = _actions with { CanDelete = true };
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Backlog });
        var deleting = Button(page, "Delete").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await Button(dialogs, answer).ClickAsync(new());
        await deleting;
        return page;
    }

    [Fact]
    public void WithoutRounds_OutsideClarify_ThereIsNoPanel() => Assert.Empty(
        RenderPage(Requirement with { Stage = WorkItemStage.Backlog }).FindAll("[data-testid=rounds-panel]"));

    [Fact]
    public void AComment_IsSent_AndThenShown()
    {
        var page = RenderPage(Requirement);
        Assert.True(Button(page, "Comment").HasAttribute("disabled"));
        page.Find("#comment").Input("Looks **good**");
        Answer(Requirement, Said(TimelineEntryKind.Comment, "Ann", new(5, "Looks good", null, null, null, null, true, [])));

        page.Find("[data-testid=comment-form]").Submit();

        Assert.Equal(
            $$"""POST {{Comments}} {"text":"Looks **good**","addressedToUserId":null,"replyToCommentId":null}""",
            Assert.Single(Changes));
        Assert.Equal("Looks good", Assert.Single(Timeline(page)).Split('|')[^1]);
        Assert.Equal("", page.Find("#comment").TextContent);
    }

    [Fact]
    public async Task AskingAMember_SendsAQuestionToThem()
    {
        var page = RenderPage(Requirement);
        page.Find("#comment").Input("Which one?");
        var asked = page.FindComponent<MudSelect<int?>>();
        await page.InvokeAsync(() => asked.Instance.ValueChanged.InvokeAsync(11));

        Assert.Equal("Ask", page.Find("[data-testid=comment-form] button[type=submit]").TextContent.Trim());
        page.Find("[data-testid=comment-form]").Submit();

        Assert.Contains("\"addressedToUserId\":11", Assert.Single(Changes));
    }

    [Fact]
    public async Task AReply_GoesToItsQuestion_AndCanBeCalledOff()
    {
        var page = RenderPage(Requirement, Said(
            TimelineEntryKind.Question, "Ann", new(2, "Which one?", null, "Bob", null, null, false, [])));
        page.Find("#comment").Input("The second");

        await Button(page, "Reply").ClickAsync(new());
        Assert.Equal("Reply to Ann's question", Text(page, "comment-heading"));
        Assert.Empty(page.FindComponents<MudSelect<int?>>());
        await Button(page, "Do not reply").ClickAsync(new());
        Assert.Equal("Add a comment", Text(page, "comment-heading"));

        await Button(page, "Reply").ClickAsync(new());
        page.Find("[data-testid=comment-form]").Submit();

        Assert.Contains("{\"text\":\"The second\",\"addressedToUserId\":null,\"replyToCommentId\":2}", Assert.Single(Changes));
        Assert.Equal("Add a comment", Text(page, "comment-heading"));
    }

    [Fact]
    public void ACommentsFiles_AreSentAfterIt_AndARefusedOneDoesNotSendTheCommentAgain()
    {
        const string attach = $"POST {Comments}/5/attachments";
        var page = RenderPage(Requirement);
        page.Find("#comment").Input("See the picture");
        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromText("one", "screen.png"), InputFileContent.CreateFromText("two", "run.webm", contentType: "video/webm"));
        _api.Refuse(attach, HttpStatusCode.BadRequest, new { detail = "screen.png is not an image." });

        page.Find("[data-testid=comment-form]").Submit();

        Assert.Equal("screen.png is not an image.", Text(page, "comment-error"));
        Assert.Contains("was added", Text(page, "added"));

        _api.Answer(attach, new AttachmentDto(1, "screen.png", "image/png", 3, ""));
        page.Find("[data-testid=comment-form]").Submit();

        Assert.Equal(
            ["POST " + Comments, attach, attach, attach],
            Changes.Select(request => string.Join(' ', request.Split(' ').Take(2))));
        Assert.Empty(page.FindAll("[data-testid=files], [data-testid=added], [data-testid=comment-error]"));
    }

    [Fact]
    public async Task OnlyACommentThePersonCanChange_IsEdited()
    {
        var page = RenderPage(
            Requirement,
            Said(TimelineEntryKind.Comment, "Ann", new(1, "Looks god", null, null, null, null, true, [])),
            Said(TimelineEntryKind.Comment, "Bob", new(2, "To me too", null, null, null, null, false, [])));
        _api.Answer($"PUT {Comments}/1", status: HttpStatusCode.NoContent);
        Assert.Single(page.FindAll("button"), button => button.TextContent.Trim() == "Edit");

        await Button(page, "Edit").ClickAsync(new());
        page.Find("#edited-comment").Input("Looks good");
        page.Find("[data-testid=edit-form]").Submit();

        Assert.Equal($$"""PUT {{Comments}}/1 {"text":"Looks good"}""", Assert.Single(Changes));
        Assert.Empty(page.FindAll("[data-testid=edit-form]"));
    }

    [Fact]
    public async Task AnEditTheApiRefuses_SaysWhy_AndKeepsWhatWasWritten()
    {
        var page = RenderPage(
            Requirement, Said(TimelineEntryKind.Comment, "Ann", new(1, "Looks god", null, null, null, null, true, [])));
        _api.Refuse($"PUT {Comments}/1", HttpStatusCode.Conflict, new { detail = "It has a reply." });

        await Button(page, "Edit").ClickAsync(new());
        page.Find("[data-testid=edit-form]").Submit();

        Assert.Equal("It has a reply.", Text(page, "timeline-error"));
        Assert.Single(page.FindAll("[data-testid=edit-form]"));
    }

    [Theory]
    [InlineData("Delete", true)]
    [InlineData("Cancel", false)]
    public async Task AComment_IsDeleted_OnlyOnceConfirmed(string answer, bool deletes)
    {
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage(
            Requirement, Said(TimelineEntryKind.Comment, "Ann", new(1, "Looks good", null, null, null, null, true, [])));
        _api.Answer($"DELETE {Comments}/1", status: HttpStatusCode.NoContent);

        var deleting = Button(page, "Delete").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await Button(dialogs, answer).ClickAsync(new());
        await deleting;

        Assert.Equal(deletes, Changes.Contains($"DELETE {Comments}/1"));
    }

    [Fact]
    public void TheTasks_AreListed_WithStageAssigneeAndDueDate_AndHowManyAreDone()
    {
        var (late, stuck) = (TaskOf(13, WorkItemStage.Develop), TaskOf(14, WorkItemStage.Backlog));
        _tasks.AddRange(
        [
            late with { Item = late.Item with { Assignee = new(11, "Bob"), DueDate = new(2026, 1, 8), IsOverdue = true } },
            stuck with { Item = stuck.Item with { BlockedReason = "No data", DeferredReason = "Next year" } },
            TaskOf(15, WorkItemStage.Done)
        ]);

        var page = RenderPage(Requirement);

        Assert.Equal("1 of 3 done", Text(page, "tasks-done"));
        Assert.Equal(
            [
                "/projects/7/items/13|TASK-13 Part 13|Develop|Assigned to Bob|Due 8 Jan 2026|Overdue",
                "/projects/7/items/14|TASK-14 Part 14|Backlog, blocked, deferred|Not assigned||",
                "/projects/7/items/15|TASK-15 Part 15|Done|Not assigned||"
            ],
            page.FindAll("[data-testid=tasks] > li").Select(task => string.Join('|',
                new[] { task.QuerySelector("a")!.GetAttribute("href"), task.QuerySelector("a")!.TextContent }
                    .Concat(new[] { "task-stage", "assignee", "due", "overdue" }
                        .Select(part => task.QuerySelector($"[data-testid={part}]")?.TextContent.Trim())))));
    }

    [Fact]
    public void OnlyARequirementOrAnIssue_HasTasks()
    {
        var page = RenderPage(Requirement);
        Assert.Empty(page.FindAll("[data-testid=tasks], [data-testid=tasks-done]"));
        Assert.NotNull(Button(page, "Add task"));

        page = RenderPage(Requirement with { Type = WorkItemType.Task, ParentNumber = 3 });

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Add task");
    }

    [Fact]
    public async Task ATask_IsAdded_WithAnAssigneeAndADueDate_AndARefusalKeepsWhatWasWritten()
    {
        const string items = "POST api/projects/7/items";
        _actions = _actions with { CanAssign = true, CanDelete = true };
        var page = RenderPage(Requirement);
        _api.Refuse(items, HttpStatusCode.Conflict, new { detail = "Try again." });
        await Button(page, "Add task").ClickAsync(new());
        Assert.True(Button(page, "Add task").HasAttribute("disabled"));

        page.Find("#task-title").Input("Write the header");
        page.Find("#task-description").Change("In **one** row");
        var assignee = page.FindComponents<MudSelect<int?>>().Single(select => select.Instance.Label == "Assignee");
        await page.InvokeAsync(() => assignee.Instance.ValueChanged.InvokeAsync(11));
        page.Find("#task-due-date").Change("2027-02-01");
        page.Find("[data-testid=add-task]").Submit();
        Assert.Equal("Try again.", Text(page, "tasks-error"));
        Assert.Equal("Write the header", page.Find("#task-title").GetAttribute("value"));

        _api.Answer(items, Requirement);
        _tasks.Add(TaskOf(13, WorkItemStage.Backlog));
        _actions = _actions with { CanDelete = false };
        Answer(Requirement);
        page.Find("[data-testid=add-task]").Submit();

        Assert.Equal(
            items + " {\"type\":\"Task\",\"parentNumber\":12,\"title\":\"Write the header\",\"summary\":\"\","
                + "\"specificationMarkdown\":\"In **one** row\",\"acceptanceCriteria\":[],\"assigneeUserId\":11,"
                + "\"dueDate\":\"2027-02-01\"}",
            Changes[^1]);
        Assert.Equal("0 of 1 done", Text(page, "tasks-done"));
        Assert.Empty(page.FindAll("[data-testid=add-task]"));
        // An item with a task is kept.
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Delete");
    }

    [Fact]
    public async Task SomeoneWhoMayNotAssign_AddsATaskWithoutAnAssigneeOrADueDate()
    {
        var page = RenderPage(Requirement);
        _api.Answer("POST api/projects/7/items", Requirement);

        await Button(page, "Add task").ClickAsync(new());
        Assert.Empty(page.FindAll("#task-due-date"));
        page.Find("#task-title").Input("Write the header");
        page.Find("[data-testid=add-task]").Submit();

        Assert.EndsWith("\"assigneeUserId\":null,\"dueDate\":null}", Assert.Single(Changes));
    }

    [Fact]
    public async Task ATaskInTheList_IsStartedAndCompleted_AndTheCountFollows()
    {
        const string transition = "POST api/projects/7/items/13/transition";
        _tasks.Add(TaskOf(13, WorkItemStage.Backlog, WorkItemStage.Develop));
        var page = RenderPage(Requirement);
        _api.Refuse(transition, HttpStatusCode.Conflict, new { detail = "It was changed." });

        await Button(page, "Start").ClickAsync(new());
        Assert.Equal("It was changed.", Text(page, "tasks-error"));

        _api.Answer(transition, Requirement);
        _tasks[0] = TaskOf(13, WorkItemStage.Develop, WorkItemStage.Done);
        Answer(Requirement);
        await Button(page, "Start").ClickAsync(new());

        Assert.Equal(transition + " {\"rowVersion\":4,\"to\":\"Develop\",\"resolution\":null,\"reason\":null}", Changes[^1]);
        Assert.Equal(("Develop", "0 of 1 done"), (Text(page, "task-stage"), Text(page, "tasks-done")));
        Assert.Equal("Complete TASK-13", Button(page, "Complete").GetAttribute("aria-label"));

        _tasks[0] = TaskOf(13, WorkItemStage.Done);
        Answer(Requirement);
        await Button(page, "Complete").ClickAsync(new());

        Assert.Contains("\"to\":\"Done\"", Changes[^1]);
        Assert.Equal(("Done", "1 of 1 done"), (Text(page, "task-stage"), Text(page, "tasks-done")));
        Assert.Empty(page.FindAll("[data-testid=tasks] button"));
    }

    [Fact]
    public async Task ATaskInTheList_IsReassigned()
    {
        const string assignment = "PUT api/projects/7/items/13/assignment";
        _actions = _actions with { CanAssign = true };
        var task = TaskOf(13, WorkItemStage.Develop);
        _tasks.Add(task with { Item = task.Item with { Assignee = new(10, "Ann"), DueDate = new(2027, 1, 8) } });
        var page = RenderPage(Requirement);
        _api.Answer(assignment, Requirement);

        await Button(page, "Reassign").ClickAsync(new());
        var assignee = page.FindComponents<MudSelect<int?>>().Single(select => select.Instance.Label == "Assignee");
        await page.InvokeAsync(() => assignee.Instance.ValueChanged.InvokeAsync(11));
        _tasks[0] = task with { Item = task.Item with { Assignee = new(11, "Bob") } };
        Answer(Requirement);
        page.Find("[data-testid=tasks] [data-testid=assignment-form]").Submit();

        Assert.Equal(assignment + " {\"rowVersion\":4,\"assigneeUserId\":11,\"dueDate\":\"2027-01-08\"}", Assert.Single(Changes));
        Assert.Equal("Assigned to Bob", page.Find("[data-testid=tasks] [data-testid=assignee]").TextContent);
    }

    [Fact]
    public void SomeoneWhoMayDoNothingOnTheTasks_IsOfferedNothing()
    {
        _tasks.Add(TaskOf(13, WorkItemStage.Backlog));

        Assert.Empty(RenderPage(Requirement).FindAll("[data-testid=tasks] button"));
    }

    [Theory]
    [InlineData(WorkItemStage.Develop, "Start")]
    [InlineData(WorkItemStage.Done, "Complete")]
    public async Task ATasksOwnPage_OffersItsMoveByName_AndReassign(WorkItemStage to, string button)
    {
        var task = TaskOf(13, WorkItemStage.Backlog).Item;
        Assert.DoesNotContain(RenderPage(task).FindAll("button"), b => b.TextContent.Trim() == "Reassign");
        _actions = _actions with { CanAssign = true, Moves = [new(to, false)] };
        var page = RenderPage(task);
        _api.Answer("POST api/projects/7/items/13/transition", task);
        Assert.Equal([button], MoveButtons(page));
        Assert.NotNull(Button(page, "Reassign"));

        await Button(page, button).ClickAsync(new());

        Assert.Contains($"\"to\":\"{to}\"", Assert.Single(Changes));
    }

    [Fact]
    public void ABlockedAndDeferredTask_SaysWhy_AndLinksToItsParent()
    {
        var page = RenderPage(Requirement with
        {
            Type = WorkItemType.Task,
            PriorityRank = null,
            ParentNumber = 3,
            BlockedReason = "No test data",
            DeferredReason = "Next year"
        });

        Assert.Equal("Task · Clarify", Text(page, "facts"));
        Assert.Contains("No test data", Text(page, "blocked"));
        Assert.Contains("Next year", Text(page, "deferred"));
        Assert.Equal("/projects/7/items/3", page.Find("[data-testid=parent]").GetAttribute("href"));
    }

    [Theory]
    [InlineData(WorkItemResolution.WontDo, "won't do")]
    [InlineData(WorkItemResolution.CannotReproduce, "cannot reproduce")]
    [InlineData(WorkItemResolution.NotIntended, "not intended")]
    [InlineData(WorkItemResolution.Duplicate, "duplicate")]
    public void AClosedItem_SaysHowItWasResolved(WorkItemResolution resolution, string expected)
    {
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Closed, Resolution = resolution });

        Assert.Equal($"Requirement · Closed: {expected} · Priority 3", Text(page, "facts"));
    }

    [Fact]
    public void TheAttachments_AreLinksThatDownloadThem()
    {
        _attachments.Add(new(4, "screen.png", "image/png", 1_600_000, ""));
        _attachments.Add(new(5, "intake.form.json", "application/json", 1025, ""));

        var page = RenderPage(Requirement);

        Assert.Equal(
            [
                "/projects/7/items/12/attachments/4|screen.png|screen.png (1.5 MB)",
                "/projects/7/items/12/attachments/5|intake.form.json|intake.form.json (2 KB)"
            ],
            page.FindAll("[data-testid=attachments] li").Select(file => string.Join('|',
                file.QuerySelector("a")!.GetAttribute("href"),
                file.QuerySelector("a")!.GetAttribute("download"),
                string.Join(' ', file.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))));
    }

    [Fact]
    public void WithoutAttachments_ThereIsNoListOfThem() =>
        Assert.Empty(RenderPage(Requirement).FindAll("[data-testid=attachments]"));

    [Fact]
    public void AnotherItemsNumber_ShowsThatItem()
    {
        var page = RenderPage(Requirement);
        page.Find("#comment").Input("About REQ-12");
        Answer(Requirement with { Number = 13, Key = "REQ-13" });

        page.Render(parameters => parameters.Add(p => p.Number, 13));

        Assert.Equal("REQ-13 Export", page.Find("h1").TextContent);
        Assert.True(Button(page, "Comment").HasAttribute("disabled"));
    }

    [Fact]
    public void AnItemTheApiRefuses_ShowsOnlyTheReason()
    {
        var page = Render<ItemPage>(parameters => parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, 99));

        Assert.Contains("not found", Text(page, "error"));
        Assert.Empty(page.FindAll("h1"));
    }

    private void ActAs(ProjectRole role) =>
        _api.Answer("GET api/projects/7", new ProjectDto(7, "Website", false, [role], [role], false));

    private IRenderedComponent<ItemPage> RenderPage(WorkItemDto item, params TimelineEntryDto[] timeline)
    {
        Answer(item, timeline);
        return Render<ItemPage>(parameters => parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, item.Number));
    }

    private void Answer(WorkItemDto item, params TimelineEntryDto[] timeline)
    {
        _api.Answer($"GET api/projects/7/items/{item.Number}", item);
        _api.Answer($"GET api/projects/7/items/{item.Number}/actions", _actions);
        _api.Answer($"GET api/projects/7/items/{item.Number}/timeline", timeline);
        _api.Answer($"GET api/projects/7/items/{item.Number}/links", new List<ItemLinkDto>());
        _api.Answer($"GET api/projects/7/items/{item.Number}/attachments", _attachments);
        _api.Answer($"GET api/projects/7/items/{item.Number}/tasks", _tasks);
        _api.Answer(
            $"GET api/projects/7/items/{item.Number}/rounds", new RefinementRoundsDto(_rounds, _rounds.Count >= 2));
    }

    /// <summary>A task of the requirement, with the moves the person may make on it.</summary>
    private static ItemTaskDto TaskOf(int number, WorkItemStage stage, params WorkItemStage[] moves) => new(
        Requirement with
        {
            Number = number,
            Key = $"TASK-{number}",
            Type = WorkItemType.Task,
            Title = $"Part {number}",
            Stage = stage,
            PriorityRank = null,
            ParentNumber = 12
        },
        moves.Select(to => new WorkItemMoveDto(to, false)).ToList());

    private static RefinementRoundDto OpenRound(int number) =>
        new(number, 2, null, "Ann", Morning, [new("Bob", null, null)], null, null, null);

    private static TimelineEntryDto Said(TimelineEntryKind kind, string userName, CommentDto comment) =>
        new(kind, 10, userName, Morning, null, null, null, comment);

    /// <summary>Each entry as "kind|who|when|about|text".</summary>
    private static IEnumerable<string> Timeline(IRenderedComponent<ItemPage> page) =>
        page.FindAll("[data-testid=timeline] > li").Select(entry => string.Join('|',
            new[] { "kind", "who", "when", "about", "text" }
                .Select(part => entry.QuerySelector($"[data-testid={part}]")?.TextContent.Trim())));

    private static IEnumerable<string> MoveButtons(IRenderedComponent<ItemPage> page) =>
        page.FindAll("[data-testid=moves] button").Select(button => button.TextContent.Trim());

    private static IElement Button<T>(IRenderedComponent<T> component, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        component.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static string Text(IRenderedComponent<ItemPage> page, string testId) =>
        page.Find($"[data-testid={testId}]").TextContent.Trim();
}
