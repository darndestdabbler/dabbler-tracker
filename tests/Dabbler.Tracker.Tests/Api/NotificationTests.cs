using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Dabbler.Tracker.Drafting.TestingFormDrafter;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1 with one criterion, in Develop. Beside its PM and its
/// developer it has a BA.
/// </summary>
public sealed class NotificationTests : IAsyncLifetime
{
    private const string Pm = "pm@example.test";
    private const string Ba = "other@example.test";
    private const string Developer = "developer@example.test";

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public NotificationTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Project => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}";

    private string Item => Project + "/items/1";

    private string ItemPage => $"http://localhost:5010/projects/{_api.ProjectA.Id}/items/1";

    private IEnumerable<string> Mailed => _api.Notifications.Sent.Select(mail => mail.Email);

    public async Task InitializeAsync()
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
        await OkAsync(_pm.PostAsJsonAsync(Project + "/items", new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export <all>", "", "As a file", [new(null, "Exports every row")])));
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single()
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        await MoveAsync(WorkItemStage.Develop);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task AClarificationRequest_IsMailedToThePmsAndBas_WithALinkToItsForm()
    {
        await RaiseAsync("Rows & <b>columns</b>?");

        Assert.Equal([Pm, Ba], Mailed);
        var mail = _api.Notifications.Sent[0];
        Assert.Equal("REQ-1 is blocked by a question", mail.Subject);
        Assert.Contains("REQ-1 Export &lt;all&gt;", mail.Html);
        Assert.Contains("Rows &amp; &lt;b&gt;columns&lt;/b&gt;?", mail.Html);
        Assert.Contains($"href=\"{ItemPage}/rounds/1/draft\"", mail.Html);
    }

    [Fact]
    public async Task WithoutAPm_TheDevelopersAreMailedWhatAPmIs()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, ProjectRole.Developer),
            (TrackerApiFactory.Developer, ProjectRole.EndUser),
            (TrackerApiFactory.NotOnTheProject, ProjectRole.BA));

        await RaiseAsync("Which rows?");

        Assert.Equal([Pm, Ba], Mailed);
    }

    [Fact]
    public async Task TheOnlyDeveloper_IsMailed()
    {
        _api.StaffProjectA((TrackerApiFactory.Pm, ProjectRole.Developer));

        await RaiseAsync("Which rows?");

        Assert.Equal([Pm], Mailed);
    }

    [Fact]
    public async Task AMailThatFails_UndoesNothing_AndTheOthersAreMailed()
    {
        _api.Notifications.Failing.Add(Pm);

        await RaiseAsync("Which rows?");

        Assert.Equal([Ba], Mailed);
        Assert.Equal("Which rows?", (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.BlockedReason);
    }

    [Fact]
    public async Task SomeoneWhoIsNoLongerActive_IsNotMailed()
    {
        _api.Security(security => security.AppUsers.Where(user => user.Email == Ba)
            .ExecuteUpdate(set => set.SetProperty(user => user.IsActive, false)));

        await RaiseAsync("Which rows?");

        Assert.Equal([Pm], Mailed);
    }

    [Fact]
    public async Task ANewAssignee_IsMailedOnce_WithWhoAssignedTheItem_AndItsDueDate()
    {
        await AssignItemAsync(TrackerApiFactory.Developer, new DateOnly(2027, 1, 8));

        var mail = Assert.Single(_api.Notifications.Sent);
        Assert.Equal((Developer, "REQ-1 is assigned to you"), (mail.Email, mail.Subject));
        Assert.Contains("REQ-1 Export &lt;all&gt;", mail.Html);
        Assert.Contains("pm assigned this item to you.", mail.Html);
        Assert.Contains("It is due on 8 January 2027.", mail.Html);
        Assert.Contains($"href=\"{ItemPage}\"", mail.Html);

        // Another date is no other assignee, and nobody is told that there is none.
        await AssignItemAsync(TrackerApiFactory.Developer, null);
        await AssignItemAsync(null, null);

        Assert.Single(_api.Notifications.Sent);
    }

    [Fact]
    public async Task ANewAssignee_Stands_WhenTheMailFails()
    {
        _api.Notifications.Failing.Add(Developer);

        await AssignItemAsync(TrackerApiFactory.Developer, null);

        Assert.Empty(_api.Notifications.Sent);
        Assert.Equal("developer", (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.Assignee?.Name);
    }

    [Fact]
    public async Task ANewAssignment_IsMailedToThePersonWhoIsAsked()
    {
        await AssignAsync();

        var mail = Assert.Single(_api.Mailer.Sent);
        Assert.Equal(Developer, mail.Email);
        Assert.StartsWith("http://localhost:5010/form-link#", mail.Url);
    }

    [Fact]
    public async Task ANewAssignment_Stands_WhenItsMailFails()
    {
        _api.Mailer.Failing.Add(Developer);

        var assignment = await AssignAsync();

        Assert.Empty(_api.Mailer.Sent);
        Assert.True(_api.Business(db => db.FormAssignments.IgnoreQueryFilters().Any(a => a.Id == assignment.Id)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancellation_IsMailedToThePersonWhoWasAsked_AndStandsWhenTheMailFails(bool fails)
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        if (fails)
        {
            _api.Notifications.Failing.Add(Developer);
        }

        await OkAsync(_pm.PostAsJsonAsync(
            $"{Project}/assignments/{assignment.Id}/cancel", new CancelAssignmentRequest("Asked <b>twice</b>")));

        Assert.NotNull(_api.Business(
            db => db.FormAssignments.IgnoreQueryFilters().Single(a => a.Id == assignment.Id)).CancelledAtUtc);
        if (fails)
        {
            Assert.Empty(_api.Notifications.Sent);
            return;
        }

        var mail = Assert.Single(_api.Notifications.Sent);
        Assert.Equal((Developer, "A form was cancelled"), (mail.Email, mail.Subject));
        Assert.Contains("pm cancelled the form <strong>Feedback</strong>", mail.Html);
        Assert.Contains("Asked &lt;b&gt;twice&lt;/b&gt;", mail.Html);
    }

    [Fact]
    public async Task ACorrection_IsMailedToThePersonWhoAnswered_WithItsAuthorAndItsReason()
    {
        var assignmentId = await SubmitAndCorrectAsync();

        var mail = Assert.Single(_api.Notifications.Sent);
        Assert.Equal((Developer, "Your answers were corrected"), (mail.Email, mail.Subject));
        Assert.Contains("pm corrected", mail.Html);
        Assert.Contains("<strong>Feedback</strong>", mail.Html);
        Assert.Contains("They called &amp; said &lt;b&gt;no&lt;/b&gt;", mail.Html);
        Assert.Contains($"href=\"http://localhost:5010/assignments/{assignmentId}\"", mail.Html);
    }

    [Fact]
    public async Task ACorrection_Stands_WhenItsMailFails()
    {
        _api.Notifications.Failing.Add(Developer);

        await SubmitAndCorrectAsync();

        Assert.Empty(_api.Notifications.Sent);
        Assert.Equal(1, _api.Business(db => db.FormCorrections.IgnoreQueryFilters().Count()));
    }

    [Theory]
    [InlineData(Fail, "Develop", "Failed: Exports every row (It stops)")]
    [InlineData(ChangeRequest, "Clarify", "Change request: Exports every row (It stops)")]
    public async Task ASignOffThatSendsTheItemBack_IsMailedToTheTeam_ButNotToWhoSignedOff(
        string result, string stage, string found)
    {
        await TestAsync(result);

        await SignOffAsync(result == Fail ? FailureDestination.Develop : null);

        Assert.Equal([Developer, Ba], Mailed);
        var mail = _api.Notifications.Sent[0];
        Assert.Equal("REQ-1 did not pass testing", mail.Subject);
        Assert.Contains($"It went back to {stage}.", mail.Html);
        Assert.Contains(found, mail.Html);
        Assert.Contains($"href=\"{ItemPage}\"", mail.Html);
    }

    [Fact]
    public async Task ASignOff_Stands_WhenAMailFails_AndTheOthersAreMailed()
    {
        _api.Notifications.Failing.Add(Developer);
        await TestAsync(Fail);

        await SignOffAsync(FailureDestination.Develop);

        Assert.Equal([Ba], Mailed);
        Assert.Equal(WorkItemStage.Develop, (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.Stage);
    }

    [Theory]
    [InlineData(Pass, null)]
    [InlineData(Fail, FailureDestination.LinkedIssues)]
    public async Task ASignOffThatAcceptsTheBuild_IsNotMailed(string result, FailureDestination? failures)
    {
        await TestAsync(result);

        await SignOffAsync(failures);

        Assert.Empty(_api.Notifications.Sent);
    }

    [Fact]
    public async Task TheFormLinkMail_NamesTheForm_AndHasTheLink()
    {
        var mailer = new FormLinkMailer(_api.Services.GetRequiredService<IMailer>());

        await mailer.SendAsync(Developer, "Rows & columns", "http://web.test/form-link#abc", new(2027, 1, 7, 9, 0, 0), default);

        var mail = Assert.Single(_api.Notifications.Sent);
        Assert.Equal((Developer, "A form for you to fill in"), (mail.Email, mail.Subject));
        Assert.Contains("<strong>Rows &amp; columns</strong>", mail.Html);
        Assert.Contains("href=\"http://web.test/form-link#abc\"", mail.Html);
        Assert.Contains("7 January 2027, 09:00 UTC", mail.Html);
    }

    private async Task AssignItemAsync(int? userId, DateOnly? dueDate) => await OkAsync(_pm.PutAsJsonAsync(
        Item + "/assignment", new AssignWorkItemRequest(await RowVersionAsync(), userId, dueDate)));

    private async Task RaiseAsync(string question)
    {
        var issued = await OkAsync(_pm.PostAsJsonAsync(
            Project + "/api-tokens", new IssueApiTokenRequest("dabbler")));
        using var dabbler = _api.CreateClient();
        dabbler.DefaultRequestHeaders.Authorization =
            new("Bearer", (await issued.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token);
        await OkAsync(dabbler.PostAsJsonAsync(
            ApiRoutes.Dabbler + "/items/1/clarification-requests",
            new RaiseClarificationRequest($"p{_api.ProjectA.Id}-REQ-1-r1", question)));
    }

    /// <summary>Asks the developer to fill in a form that has nothing to do with an item.</summary>
    private async Task<FormAssignmentDto> AssignAsync()
    {
        var existing = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        var formId = _api.Business(db =>
            db.FormVersions.IgnoreQueryFilters().Single(v => v.Id == existing.FormVersionId).FormDefinitionId);
        var response = await OkAsync(_pm.PostAsJsonAsync(
            $"{Project}/forms/{formId}/versions/1/assignments", new AssignFormRequest(TrackerApiFactory.Developer)));
        return (await response.Content.ReadFromJsonAsync<FormAssignmentDto>())!;
    }

    /// <summary>The developer submits a form, and the PM corrects it. Returns the assignment's id.</summary>
    private async Task<int> SubmitAndCorrectAsync()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        await OkAsync(_developer.PostAsJsonAsync(
            $"{ApiRoutes.FormAssignments}/{assignment.Id}/response/submit",
            new SaveFormResponseRequest(JsonElement.Parse("{}"), null)));
        await OkAsync(_pm.PostAsJsonAsync(
            $"{Project}/assignments/{assignment.Id}/corrections",
            new CorrectFormRequest(JsonElement.Parse("""{"a":1}"""), "They called & said <b>no</b>", null)));
        return assignment.Id;
    }

    /// <summary>Brings the item to Verify, where the developer answers its one testing round with this result.</summary>
    private async Task TestAsync(string result)
    {
        await OkAsync(_pm.PostAsJsonAsync(Item + "/development-runs", new ImportDevelopmentRunRequest(
            $"p{_api.ProjectA.Id}-REQ-1-r1", "run-1", "acme/website", [33], DevelopmentRunOutcome.Passed, "Verified",
            "main", ["78dd8ee"], "Adds the export.")));
        await OkAsync(_pm.PostAsJsonAsync(Project + "/deployments", new RecordDeploymentRequest(
            DeploymentEnvironment.Test, "https://test.example.com", "1.0", "78dd8ee", DateTimeOffset.UtcNow, [1])));
        await MoveAsync(WorkItemStage.Verify);
        var asked = await OkAsync(_pm.PostAsJsonAsync(
            Item + "/testing-rounds", new RequestTestingRequest([TrackerApiFactory.Developer])));
        var assignment = Assert.Single((await asked.Content.ReadFromJsonAsync<List<SentFormDto>>())!).Assignment;

        var criterion = Assert.Single((await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.CurrentRevision.AcceptanceCriteria).Id;
        var fields = new List<object> { new { fieldId = ResultFieldId(criterion), value = result } };
        if (result != Pass)
        {
            fields.Add(new { fieldId = NotesFieldId(criterion), value = "It stops" });
            fields.Add(new { fieldId = ScreenshotFieldId(criterion), value = "screen.gif" });
        }

        var answers = JsonSerializer.SerializeToElement(
            new { sections = new[] { new { sectionId = "criterion-1", fields } } });
        var url = $"{ApiRoutes.FormAssignments}/{assignment.Id}/response";
        var saved = await OkAsync(
            _developer.PostAsJsonAsync(url + "/save-draft", new SaveFormResponseRequest(answers, null)));
        using var image = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.ASCII.GetBytes("GIF89a")), "file", "screen.gif" }
        };
        await OkAsync(_developer.PostAsync(url + "/attachments", image));
        var savedAt = (await saved.Content.ReadFromJsonAsync<FormResponseDto>())!.SavedAtUtc;
        await OkAsync(_developer.PostAsJsonAsync(url + "/submit", new SaveFormResponseRequest(answers, savedAt)));
    }

    private async Task SignOffAsync(FailureDestination? failures) => await OkAsync(_pm.PostAsJsonAsync(
        Item + "/testing-rounds/1/sign-off", new SignOffRequest(await RowVersionAsync(), failures)));

    private async Task MoveAsync(WorkItemStage to) => await OkAsync(_pm.PostAsJsonAsync(
        Item + "/transition", new TransitionWorkItemRequest(await RowVersionAsync(), to, null, "It is clear")));

    private async Task<int> RowVersionAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.RowVersion;

    private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.Created,
            await response.Content.ReadAsStringAsync());
        return response;
    }
}
