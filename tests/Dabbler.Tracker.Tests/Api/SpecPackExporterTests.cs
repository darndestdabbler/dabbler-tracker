using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Api.SpecPacks;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DevelopmentRunOutcome = Dabbler.Tracker.Shared.WorkItems.DevelopmentRunOutcome;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1, in Clarify, with a file and one round that the
/// developer answered, with a file too.
/// </summary>
public sealed class SpecPackExporterTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public SpecPackExporterTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _api.Synthesizer.Synthesize = request => new(
            new RevisionProposal(
                request.Item.CurrentRevisionNumber,
                null,
                [new(null, "## Format\nAs a CSV file", [request.Answers[0].Reference])],
                [new(null, "It is a CSV file", [request.Answers[0].Reference])]),
            null);
    }

    private string Items => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/items";

    private string Item => Items + "/1";

    public async Task InitializeAsync()
    {
        await SucceedAsync(CreateAsync(WorkItemType.Requirement, null));
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Clarify));
        await SucceedAsync(AttachAsync(_pm, Item + "/attachments", "item.png"));
        await AskAndAnswerAsync(1, "CSV", "answer.png");
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Export_HasTheApprovedRevision_AndTheAnswersItWasBuiltFrom()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));

        var pack = await ExportAsync(Item);

        Assert.Equal(
            ($"p{_api.ProjectA.Id}-REQ-1-r2", "acme/website", _api.ProjectA.Id, 1),
            (pack.CorrelationId, pack.Repository, pack.ProjectId, pack.Number));
        Assert.Equal(
            ("REQ-1", WorkItemType.Requirement, "Export", 2), (pack.Key, pack.Type, pack.Title, pack.RevisionNumber));
        Assert.Equal(("Get it out", "## Format\nAs a CSV file"), (pack.Summary, pack.SpecificationMarkdown));
        var item = await GetAsync(Item);
        Assert.Equal(item.CurrentRevision.AcceptanceCriteria, pack.AcceptanceCriteria);
        Assert.Equal(new SpecPackAnswerDto(1, "Question 1", "CSV"), Assert.Single(pack.Answers));
        Assert.Equal(pack.CorrelationId, (await ExportAsync(Item)).CorrelationId);
    }

    [Fact]
    public async Task Export_HasAnAnswerAsItWasCorrected()
    {
        var assignmentId = _api.Business(db => db.FormAssignments.IgnoreQueryFilters().Single().Id);
        await SucceedAsync(_pm.PostAsJsonAsync(
            $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/assignments/{assignmentId}/corrections",
            new CorrectFormRequest(Form("CSV, with a header"), "They called", null)));
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));

        Assert.Equal("CSV, with a header", Assert.Single((await ExportAsync(Item)).Answers).Answer);
    }

    [Fact]
    public async Task Export_LinksTheFilesOfTheItemAndOfTheAnswers_WhichOpenWithoutSigningIn()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));

        var pack = await ExportAsync(Item);

        Assert.Equal(["item.png", "answer.png"], pack.Attachments.Select(a => a.FileName));
        Assert.InRange(pack.LinksExpireAtUtc, DateTime.UtcNow.AddDays(6), DateTime.UtcNow.AddDays(7));
        using var web = _api.CreateClientFor(TrackerApiFactory.Pm);
        web.DefaultRequestHeaders.Remove("X-App-User-Id");
        foreach (var attachment in pack.Attachments)
        {
            Assert.Equal(Png, await web.GetByteArrayAsync("api" + new Uri(attachment.Url).PathAndQuery));
        }
    }

    [Fact]
    public async Task Export_LeavesOutTheEvidenceOfARun()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));
        await SucceedAsync(_pm.PostAsJsonAsync(Item + "/development-runs", new ImportDevelopmentRunRequest(
            (await ExportAsync(Item)).CorrelationId, "s45", "acme/website", [45], DevelopmentRunOutcome.Passed,
            "Verified", "main", ["78dd8ee"], "Exports CSV")));
        _api.Business(db =>
        {
            var item = db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single();
            db.Add(RunEvidence.Record(
                db.DevelopmentRuns.IgnoreQueryFilters().Single(),
                item.CurrentRevision,
                new RunEvidenceDetails("built", 1, "Built", "The export"),
                Attachment.ForWorkItem(
                    item, "built.png", new MemoryStream(Png), TrackerApiFactory.Pm, DateTime.UtcNow, out _)!,
                out _)!);
            return db.SaveChanges();
        });

        Assert.Equal(["item.png", "answer.png"], (await ExportAsync(Item)).Attachments.Select(a => a.FileName));
    }

    [Fact]
    public async Task Export_OfAnItemEditedAfterItsApproval_StaysWithTheApprovedRevision()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));
        await SucceedAsync(_pm.PutAsJsonAsync(Item, new EditWorkItemRequest(
            (await GetAsync(Item)).RowVersion, "Export", "", "Not approved", [])));

        var pack = await ExportAsync(Item);

        Assert.Equal((2, "## Format\nAs a CSV file"), (pack.RevisionNumber, pack.SpecificationMarkdown));
    }

    [Fact]
    public async Task Export_LeavesOutAnswersThatDidNotMakeTheRevision()
    {
        // Nothing came of the first round, and the second became revision 2.
        await SucceedAsync(_pm.PostAsJsonAsync(
            Item + "/rounds/1/no-change-needed", new NoChangeNeededRequest((await GetAsync(Item)).RowVersion)));
        await AskAndAnswerAsync(2, "PDF", null);
        await ApproveProposalAsync(2);
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));
        Assert.Equal(new SpecPackAnswerDto(2, "Question 1", "PDF"), Assert.Single((await ExportAsync(Item)).Answers));

        _api.Business(db => db.Database.ExecuteSqlRaw("UPDATE FormResponses SET SubmittedAtUtc = '2999-01-01 00:00:00'"));

        var pack = await ExportAsync(Item);
        Assert.Empty(pack.Answers);
        Assert.Equal("item.png", Assert.Single(pack.Attachments).FileName);
    }

    [Fact]
    public async Task Export_OfATask_HasItsCurrentRevision()
    {
        await SucceedAsync(CreateAsync(WorkItemType.Task, 1));
        await SucceedAsync(MoveAsync(Items + "/2", WorkItemStage.Develop));

        var pack = await ExportAsync(Items + "/2");

        Assert.Equal(("TASK-2", 1), (pack.Key, pack.RevisionNumber));
        Assert.Empty(pack.Answers);
        Assert.Empty(pack.Attachments);
    }

    [Fact]
    public async Task Export_OutsideDevelop_Is409_AndWithoutARepository_Is400()
    {
        await AssertBothAsync(HttpStatusCode.Conflict, _pm);
        await AssertBothAsync(HttpStatusCode.BadRequest, _pm, repository: "");
    }

    [Fact]
    public async Task Export_IsForAPmBaOrDeveloper_OfTheProject()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        using var other = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        await AssertBothAsync(HttpStatusCode.OK, _developer);
        await AssertBothAsync(HttpStatusCode.NotFound, pmInB);
        await AssertBothAsync(HttpStatusCode.NotFound, other);

        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.EndUser];
            return db.SaveChanges();
        });
        await AssertBothAsync(HttpStatusCode.Forbidden, _developer);
    }

    [Fact]
    public async Task Markdown_IsServedAsMarkdown()
    {
        await ApproveProposalAsync();
        await SucceedAsync(MoveAsync(Item, WorkItemStage.Develop));

        var response = await _pm.GetAsync(Item + "/spec-pack/markdown?repository=acme/website");

        Assert.Equal("text/markdown", response.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("# REQ-1 Export\n", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void ToMarkdown_QuotesWhatPeopleWrote_AndNamesEverythingElse()
    {
        var criterion = Guid.NewGuid();

        var markdown = SpecPackExporter.ToMarkdown(new SpecPackDto(
            "p7-REQ-12-r3", "acme/website", 7, 12, "REQ-12", WorkItemType.Requirement, "Export", 3,
            "", "## Why\r\n\r\nAll rows", [new(criterion, "Opens in\nExcel")],
            [new(1, "Which format?", "CSV"), new(2, "Which rows?", "All\n# Really")],
            [new("screen.png", "image/png", 8, "ab", "http://web.test/attachment-links/4?expires=5")],
            new DateTime(2026, 12, 31, 9, 5, 0, DateTimeKind.Utc)));

        Assert.Equal(
            $"""
            # REQ-12 Export

            - Target repository: acme/website
            - Item: REQ-12 (Requirement), number 12 of project 7
            - Revision: 3
            - Correlation id, to give back with the results: `p7-REQ-12-r3`

            ## Specification

            > ## Why
            >
            > All rows

            ## Acceptance criteria

            - Opens in Excel (`{criterion}`)

            ## Clarification answers

            Round 1: Which format?

            > CSV

            Round 2: Which rows?

            > All
            > # Really

            ## Attachments, with links that work until 2026-12-31 09:05 UTC

            - screen.png (image/png): <http://web.test/attachment-links/4?expires=5>

            """.ReplaceLineEndings("\n"),
            markdown);
    }

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request) =>
        Assert.Equal(expected, (await request).StatusCode);

    private async Task AssertBothAsync(HttpStatusCode expected, HttpClient client, string repository = "acme/website")
    {
        await AssertStatusAsync(expected, client.GetAsync($"{Item}/spec-pack?repository={repository}"));
        await AssertStatusAsync(expected, client.GetAsync($"{Item}/spec-pack/markdown?repository={repository}"));
    }

    private async Task<SpecPackDto> ExportAsync(string item) =>
        (await _pm.GetFromJsonAsync<SpecPackDto>(item + "/spec-pack?repository=acme/website"))!;

    private async Task<WorkItemDto> GetAsync(string item) => (await _pm.GetFromJsonAsync<WorkItemDto>(item))!;

    private Task<HttpResponseMessage> CreateAsync(WorkItemType type, int? parent) => _pm.PostAsJsonAsync(
        Items, new CreateWorkItemRequest(type, parent, "Export", "Get it out", "As a file", []));

    private async Task<HttpResponseMessage> MoveAsync(string item, WorkItemStage to) => await _pm.PostAsJsonAsync(
        item + "/transition", new TransitionWorkItemRequest((await GetAsync(item)).RowVersion, to, null, null));

    private async Task AskAndAnswerAsync(int round, string answer, string? fileName)
    {
        await SucceedAsync(_pm.PostAsJsonAsync(
            Item + "/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer])));
        await SucceedAsync(_pm.PutAsJsonAsync($"{Item}/rounds/{round}/draft", new SubmitFormDraftRequest(Form())));
        var sent = await _pm.PostAsJsonAsync($"{Item}/rounds/{round}/send", new SendRoundRequest(Form()));
        var assignmentId = (await sent.Content.ReadFromJsonAsync<List<SentFormDto>>())![0].Assignment.Id;
        var response = $"{ApiRoutes.FormAssignments}/{assignmentId}/response";
        DateTime? savedAt = null;
        if (fileName is not null)
        {
            await SucceedAsync(_developer.PostAsJsonAsync(
                response + "/save-draft", new SaveFormResponseRequest(Form(answer), null)));
            await SucceedAsync(AttachAsync(_developer, response + "/attachments", fileName));
            savedAt = _api.Business(db => db.FormResponses.IgnoreQueryFilters()
                .Single(r => r.FormAssignmentId == assignmentId).SavedAtUtc);
        }

        await SucceedAsync(_developer.PostAsJsonAsync(
            response + "/submit", new SaveFormResponseRequest(Form(answer), savedAt)));
    }

    private async Task ApproveProposalAsync(int round = 1)
    {
        var url = $"{Item}/rounds/{round}";
        await SucceedAsync(_pm.PostAsync(url + "/proposal", null));
        var proposal = (await _pm.GetFromJsonAsync<RoundProposalDto>(url + "/proposal"))!.Proposal!;
        await SucceedAsync(_pm.PostAsJsonAsync(url + "/approve", new ApproveRevisionRequest(
            (await GetAsync(Item)).RowVersion,
            proposal.SpecificationMarkdown,
            proposal.AcceptanceCriteria.Select(c => new AcceptanceCriterionInput(c.CriterionId, c.After!)).ToList())));
    }

    private static async Task<HttpResponseMessage> AttachAsync(HttpClient client, string url, string fileName)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Png), "file", fileName } };
        return await client.PostAsync(url, form);
    }

    private static async Task SucceedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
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
                fields = Enumerable.Range(1, 3).Select(n => new
                {
                    fieldId = $"q{n}", fieldLabel = $"Question {n}", fieldType = "text", value = n == 1 ? answer : null
                })
            }
        }
    });
}
