using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Dabbler.Tracker.Web.Services;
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

    private const string Links = "api/projects/7/items/12/links";
    private const string Rounds = "api/projects/7/items/12/rounds";
    private const string Comments = "api/projects/7/items/12/comments";

    private readonly FakeTrackerApi _api = new();
    private readonly List<AttachmentDto> _attachments = [];
    private readonly List<ItemLinkDto> _links = [];
    private readonly List<RefinementRoundDto> _rounds = [];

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
    public void TheLinks_ReadFromThisItem_AndLeadToTheOthers()
    {
        _links.Add(new(1, ItemLinkType.Blocks, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));
        _links.Add(new(2, ItemLinkType.Blocks, false, 3, "ISS-3", "No header", WorkItemStage.Done));
        _links.Add(new(3, ItemLinkType.Duplicates, true, 4, "REQ-4", "Save", WorkItemStage.Closed));
        _links.Add(new(4, ItemLinkType.Duplicates, false, 5, "REQ-5", "Keep", WorkItemStage.Backlog));
        _links.Add(new(5, ItemLinkType.RelatesTo, false, 6, "TASK-6", "Write", WorkItemStage.Verify));
        _links.Add(new(6, ItemLinkType.Against, true, 7, "REQ-7", "Sort", WorkItemStage.Done));
        _links.Add(new(7, ItemLinkType.Against, false, 8, "ISS-8", "Unsorted", WorkItemStage.Backlog));
        _links.Add(new(8, ItemLinkType.Changes, true, 9, "REQ-9", "Filter", WorkItemStage.Done));
        _links.Add(new(9, ItemLinkType.Changes, false, 10, "REQ-10", "Search", WorkItemStage.Develop));

        var page = RenderPage(Requirement);

        var links = page.FindAll("[data-testid=links] li");
        Assert.Equal(
            [
                "Blocks ISS-2 Slow (Backlog)",
                "Is blocked by ISS-3 No header (Done)",
                "Duplicates REQ-4 Save (Closed)",
                "Is duplicated by REQ-5 Keep (Backlog)",
                "Relates to TASK-6 Write (Verify)",
                "Is against REQ-7 Sort (Done)",
                "Has against it ISS-8 Unsorted (Backlog)",
                "Changes REQ-9 Filter (Done)",
                "Is changed by REQ-10 Search (Develop)"
            ],
            links.Select(link => string.Join(
                ' ', link.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
        Assert.Equal("/projects/7/items/2", links[0].QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void ALink_IsAdded_ByTheOtherItemsNumber()
    {
        _api.Answer("POST " + Links, status: HttpStatusCode.NoContent);
        var page = RenderPage(Requirement);
        Assert.Empty(page.FindAll("[data-testid=links]"));
        Assert.True(Button(page, "Add link").HasAttribute("disabled"));
        page.Find("#link-target").Input("2");
        _links.Add(new(1, ItemLinkType.RelatesTo, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));

        page.Find("[data-testid=add-link]").Submit();

        Assert.Equal($$"""POST {{Links}} {"type":"RelatesTo","targetNumber":2}""", Assert.Single(Changes));
        Assert.Single(page.FindAll("[data-testid=links] li"));
        Assert.True(Button(page, "Add link").HasAttribute("disabled"));
    }

    [Fact]
    public void ALinkTheApiRefuses_SaysWhy()
    {
        _api.Refuse("POST " + Links, HttpStatusCode.Conflict, new { detail = "Already linked." });
        var page = RenderPage(Requirement);
        page.Find("#link-target").Input("2");

        page.Find("[data-testid=add-link]").Submit();

        Assert.Equal("Already linked.", Text(page, "links-error"));
        Assert.False(Button(page, "Add link").HasAttribute("disabled"));
    }

    [Fact]
    public void ALink_IsRemoved()
    {
        _links.Add(new(9, ItemLinkType.Blocks, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));
        _api.Answer($"DELETE {Links}/9", status: HttpStatusCode.NoContent);
        var page = RenderPage(Requirement);
        _links.Clear();

        page.Find("button[aria-label='Remove the link to ISS-2']").Click();

        Assert.Equal($"DELETE {Links}/9", Assert.Single(Changes));
        Assert.Empty(page.FindAll("[data-testid=links]"));
    }

    [Fact]
    public void TheRounds_SayWhoWasAsked_WhoAnswered_AndWhatWasDecided()
    {
        _rounds.Add(new(
            1, 1, null, "Ann", Morning,
            [new("Bob", Morning, Morning.AddHours(1)), new("Cid", Morning, null)],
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
        _api.Answer($"GET api/projects/7/items/{item.Number}/timeline", timeline);
        _api.Answer($"GET api/projects/7/items/{item.Number}/links", _links);
        _api.Answer($"GET api/projects/7/items/{item.Number}/attachments", _attachments);
        _api.Answer(
            $"GET api/projects/7/items/{item.Number}/rounds", new RefinementRoundsDto(_rounds, _rounds.Count >= 2));
    }

    private static RefinementRoundDto OpenRound(int number) =>
        new(number, 2, null, "Ann", Morning, [new("Bob", null, null)], null, null, null);

    private static TimelineEntryDto Said(TimelineEntryKind kind, string userName, CommentDto comment) =>
        new(kind, 10, userName, Morning, null, null, null, comment);

    /// <summary>Each entry as "kind|who|when|about|text".</summary>
    private static IEnumerable<string> Timeline(IRenderedComponent<ItemPage> page) =>
        page.FindAll("[data-testid=timeline] > li").Select(entry => string.Join('|',
            new[] { "kind", "who", "when", "about", "text" }
                .Select(part => entry.QuerySelector($"[data-testid={part}]")?.TextContent.Trim())));

    private static IElement Button<T>(IRenderedComponent<T> component, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        component.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static string Text(IRenderedComponent<ItemPage> page, string testId) =>
        page.Find($"[data-testid={testId}]").TextContent.Trim();
}
