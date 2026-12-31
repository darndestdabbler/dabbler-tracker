using System.Net;
using System.Net.Http.Json;
using System.Text;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, in Backlog, and TASK-2, in Develop.</summary>
public sealed class DabblerEndpointsTests : IAsyncLifetime
{
    private const string DabblerItem = ApiRoutes.Dabbler + "/items/2";
    private const string DabblerRuns = DabblerItem + "/runs";
    private const string Pack = "/spec-pack?repository=acme/website";

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _dabbler;

    public DabblerEndpointsTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _dabbler = _api.CreateClient();
    }

    private string Items => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/items";

    private string Item => Items + "/2";

    private ImportDevelopmentRunRequest Run => new(
        $"p{_api.ProjectA.Id}-TASK-2-r1", "s32-a", "acme/website", [32], DevelopmentRunOutcome.Passed,
        "Verified after 1 round", "main", ["78dd8ee"], "Exports CSV");

    public async Task InitializeAsync()
    {
        await SignInAsync(_dabbler, _pm, _api.ProjectA);
        await CreateAsync(WorkItemType.Requirement, null);
        await CreateAsync(WorkItemType.Task, 1);
        await MoveAsync(WorkItemStage.Develop);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _dabbler.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SpecPack_IsPulled_AndItsRunIsRecorded_InTheNameOfWhoIssuedTheToken()
    {
        var pack = (await _dabbler.GetFromJsonAsync<SpecPackDto>(DabblerItem + Pack))!;
        Assert.Equal(("TASK-2", 1, "acme/website"), (pack.Key, pack.RevisionNumber, pack.Repository));

        await PostAsync(HttpStatusCode.OK, Run with { CorrelationId = pack.CorrelationId });

        var run = Assert.Single(await ListAsync());
        Assert.Equal(("s32-a", 1, "Exports CSV"), (run.RunId, run.RevisionNumber, run.ChangeSummary));
        var entry = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline"))![^1];
        Assert.Equal((TimelineEntryKind.Imported, "pm"), (entry.Kind, entry.UserName));
    }

    [Fact]
    public async Task SpecPack_OutsideDevelop_Is409_AndWithoutARepository_Is400()
    {
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await _dabbler.GetAsync(ApiRoutes.Dabbler + "/items/1" + Pack)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _dabbler.GetAsync(DabblerItem + "/spec-pack")).StatusCode);
    }

    [Fact]
    public async Task ARunPostedAgain_IsAnsweredWithTheRecordedOne_AlsoAfterTheItemMovedOn()
    {
        var first = await ReadRunAsync(await PostAsync(HttpStatusCode.OK, Run));

        var again = await ReadRunAsync(await PostAsync(HttpStatusCode.OK, Run with { ChangeSummary = "Other" }));
        await EditAsync();
        var afterAnEdit = await ReadRunAsync(await PostAsync(HttpStatusCode.OK, Run));
        await MoveAsync(WorkItemStage.Done);
        var afterDevelop = await ReadRunAsync(await PostAsync(HttpStatusCode.OK, Run));

        Assert.All([again, afterAnEdit, afterDevelop], run => Assert.Equivalent(first, run, strict: true));
        Assert.Single(await ListAsync());
        var timeline = await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline");
        Assert.Single(timeline!, entry => entry.Kind == TimelineEntryKind.Imported);
    }

    [Fact]
    public async Task ResultsOfAnOutdatedRevision_Are409_UntilTheyAreOfTheOneToDevelop()
    {
        await EditAsync();

        var refused = await PostAsync(HttpStatusCode.Conflict, Run);

        Assert.StartsWith(
            "The results are of an outdated revision. Revision 2 of TASK-2",
            (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Empty(await ListAsync());
        await PostAsync(HttpStatusCode.OK, Run with { CorrelationId = $"p{_api.ProjectA.Id}-TASK-2-r2" });
        Assert.Equal(2, Assert.Single(await ListAsync()).RevisionNumber);
    }

    [Fact]
    public async Task NewResults_OutsideDevelop_Are409_AndWrongOnes_Are400()
    {
        await PostAsync(HttpStatusCode.BadRequest, Run with { CorrelationId = "unknown" });
        await PostAsync(HttpStatusCode.BadRequest, Run with { SessionNumbers = [] });
        await PostAsync(HttpStatusCode.BadRequest, Run with { Outcome = null });
        await MoveAsync(WorkItemStage.Done);

        await PostAsync(HttpStatusCode.Conflict, Run);

        Assert.Empty(await ListAsync());
    }

    [Fact]
    public async Task Evidence_IsRecordedOnce_AsAnAttachmentOfTheItem_AlsoAfterTheItemMovedOn()
    {
        await PostAsync(HttpStatusCode.OK, Run);

        var first = await ReadEvidenceAsync(await PostEvidenceAsync(HttpStatusCode.OK));
        var again = await ReadEvidenceAsync(await PostEvidenceAsync(HttpStatusCode.OK, title: "Other"));
        await EditAsync();
        var afterAnEdit = await ReadEvidenceAsync(await PostEvidenceAsync(HttpStatusCode.OK));
        await MoveAsync(WorkItemStage.Done);
        var afterDevelop = await ReadEvidenceAsync(await PostEvidenceAsync(HttpStatusCode.OK));

        Assert.Equal(("list", 2, "The list", "Every row"), (first.Key, first.Order, first.Title, first.Caption));
        Assert.All([again, afterAnEdit, afterDevelop], evidence => Assert.Equal(first, evidence));
        Assert.Equal(first.Attachment, Assert.Single(await ListFilesAsync()));
        Assert.Equal(("list.gif", "image/gif"), (first.Attachment.FileName, first.Attachment.ContentType));
        Assert.Single(_api.StoredFiles());
    }

    [Fact]
    public async Task Evidence_OfAnOutdatedRevision_Is409()
    {
        await PostAsync(HttpStatusCode.OK, Run);
        await EditAsync();

        var refused = await PostEvidenceAsync(HttpStatusCode.Conflict);

        Assert.StartsWith(
            "The evidence is of an outdated revision. Revision 2 of TASK-2",
            (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        await AssertNoFilesAsync();
    }

    [Fact]
    public async Task NewEvidence_OfAnUnknownRun_Is404_OutsideDevelop_Is409_AndWrongOne_Is400()
    {
        await PostEvidenceAsync(HttpStatusCode.NotFound);
        await PostAsync(HttpStatusCode.OK, Run);
        await PostEvidenceAsync(HttpStatusCode.BadRequest, title: "");
        await PostEvidenceAsync(HttpStatusCode.BadRequest, criterionId: Guid.NewGuid().ToString());
        await PostEvidenceAsync(HttpStatusCode.BadRequest, content: "text");
        await PostEvidenceAsync(HttpStatusCode.BadRequest, content: TrackerApiFactory.FormWithRules);
        await MoveAsync(WorkItemStage.Done);

        await PostEvidenceAsync(HttpStatusCode.Conflict);

        await AssertNoFilesAsync();
    }

    [Fact]
    public async Task Evidence_ThatIsTooLarge_Is413()
    {
        await PostAsync(HttpStatusCode.OK, Run);
        _api.Services.GetRequiredService<IOptions<AttachmentOptions>>().Value.MaxImageBytes = 5;

        await PostEvidenceAsync(HttpStatusCode.RequestEntityTooLarge);

        await AssertNoFilesAsync();
    }

    [Fact]
    public async Task AToken_ReachesTheItemsOfItsOwnProjectOnly()
    {
        // One project in another organization, and one in the same.
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        var sibling = (await (await _pm.PostAsJsonAsync(ApiRoutes.Projects, new { Name = "Sibling" }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ProjectDto>())!;
        foreach (var (pm, projectId) in new[] { (pmInB, _api.ProjectB.Id), (_pm, sibling.Id) })
        {
            using var other = _api.CreateClient();
            await SignInAsync(other, pm, projectId);

            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(DabblerItem + Pack)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(DabblerRuns, Run)).StatusCode);
            await PostEvidenceAsync(HttpStatusCode.NotFound, client: other);
        }

        Assert.Empty(await ListAsync());
    }

    [Fact]
    public async Task WithoutAToken_Is401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _pm.GetAsync(DabblerItem + Pack)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _pm.PostAsJsonAsync(DabblerRuns, Run)).StatusCode);
        await PostEvidenceAsync(HttpStatusCode.Unauthorized, client: _pm);
    }

    [Fact]
    public async Task ARun_OfAnArchivedProject_IsRefused_UntilItIsRestored_ButItsSpecPackIsRead()
    {
        await _api.AssertRefusedUntilRestoredAsync(
            () => _dabbler.PostAsJsonAsync(DabblerRuns, Run),
            () => Assert.Empty(_api.Business(db => db.DevelopmentRuns.IgnoreQueryFilters().ToList())));

        await _api.ArchiveProjectAAsync();
        Assert.Equal(HttpStatusCode.OK, (await _dabbler.GetAsync(DabblerItem + Pack)).StatusCode);
    }

    private static Task SignInAsync(HttpClient client, HttpClient pm, Project project) =>
        SignInAsync(client, pm, project.Id);

    private static async Task SignInAsync(HttpClient client, HttpClient pm, int projectId)
    {
        var issued = await pm.PostAsJsonAsync(
            $"{ApiRoutes.Projects}/{projectId}/api-tokens", new IssueApiTokenRequest("dabbler"));
        issued.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization =
            new("Bearer", (await issued.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token);
    }

    private async Task<HttpResponseMessage> PostAsync(HttpStatusCode expected, ImportDevelopmentRunRequest run)
    {
        var response = await _dabbler.PostAsJsonAsync(DabblerRuns, run);
        Assert.Equal(expected, response.StatusCode);
        return response;
    }

    private async Task<HttpResponseMessage> PostEvidenceAsync(
        HttpStatusCode expected,
        string title = "The list",
        string? criterionId = null,
        string content = "GIF89a",
        HttpClient? client = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("s32-a"), "runId" },
            { new StringContent("list"), "key" },
            { new StringContent("2"), "order" },
            { new StringContent(title), "title" },
            { new StringContent("Every row"), "caption" },
            { new StringContent(criterionId ?? ""), "criterionId" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "file", "list.gif" }
        };
        var response = await (client ?? _dabbler).PostAsync(DabblerRuns + "/evidence", form);
        Assert.Equal(expected, response.StatusCode);
        return response;
    }

    private static async Task<RunEvidenceDto> ReadEvidenceAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<RunEvidenceDto>())!;

    private async Task<List<AttachmentDto>> ListFilesAsync() =>
        (await _pm.GetFromJsonAsync<List<AttachmentDto>>(Item + "/attachments"))!;

    private async Task AssertNoFilesAsync()
    {
        Assert.Empty(await ListFilesAsync());
        Assert.Empty(_api.StoredFiles());
    }

    private static async Task<DevelopmentRunDto> ReadRunAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<DevelopmentRunDto>())!;

    private async Task<List<DevelopmentRunDto>> ListAsync() =>
        (await _pm.GetFromJsonAsync<List<DevelopmentRunDto>>(Item + "/development-runs"))!;

    private async Task CreateAsync(WorkItemType type, int? parent) => (await _pm.PostAsJsonAsync(
        Items, new CreateWorkItemRequest(type, parent, "Export", "", "", []))).EnsureSuccessStatusCode();

    private async Task EditAsync() => (await _pm.PutAsJsonAsync(
        Item, new EditWorkItemRequest(await RowVersionAsync(), "Export", "", "More", []))).EnsureSuccessStatusCode();

    private async Task MoveAsync(WorkItemStage to) => (await _pm.PostAsJsonAsync(
        Item + "/transition", new TransitionWorkItemRequest(await RowVersionAsync(), to, null, null)))
        .EnsureSuccessStatusCode();

    private async Task<int> RowVersionAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.RowVersion;
}
