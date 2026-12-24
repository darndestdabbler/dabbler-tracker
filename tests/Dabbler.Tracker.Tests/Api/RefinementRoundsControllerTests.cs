using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DomainOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, which is in Clarify, and REQ-2, which is in Backlog.</summary>
public sealed class RefinementRoundsControllerTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public RefinementRoundsControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    public async Task InitializeAsync()
    {
        foreach (var title in new[] { "Export", "Import" })
        {
            (await _pm.PostAsJsonAsync(
                Items, new CreateWorkItemRequest(WorkItemType.Requirement, null, title, "", "", [])))
                .EnsureSuccessStatusCode();
        }

        (await _pm.PostAsJsonAsync(
            Items + "/1/transition", new TransitionWorkItemRequest(1, WorkItemStage.Clarify, null, null)))
            .EnsureSuccessStatusCode();
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task RequestClarification_OpensARoundOnTheCurrentRevision_WhichEveryMemberSees()
    {
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Items + "/1"))!;
        (await _pm.PutAsJsonAsync(Items + "/1", new EditWorkItemRequest(item.RowVersion, "Export", "As a file", "", [])))
            .EnsureSuccessStatusCode();
        var before = await _pm.GetStringAsync(Items + "/1");

        AssertStatus(
            HttpStatusCode.NoContent,
            await RequestAsync(_pm, 1, [TrackerApiFactory.Developer, TrackerApiFactory.Pm, TrackerApiFactory.Developer]));

        var rounds = (await _developer.GetFromJsonAsync<RefinementRoundsDto>(Items + "/1/rounds"))!;
        var round = Assert.Single(rounds.Rounds);
        Assert.Equal((1, 2, "pm"), (round.RoundNumber, round.BaseRevisionNumber, round.RequestedByName));
        Assert.Equal([new("developer", null, null), new("pm", null, null)], round.Recipients);
        Assert.Null(round.Reason);
        Assert.Null(round.Outcome);
        Assert.Null(round.DecidedByName);
        Assert.False(rounds.NextNeedsReason);
        Assert.Equal(before, await _pm.GetStringAsync(Items + "/1"));
        Assert.Empty(_api.Mailer.Sent);
    }

    [Fact]
    public async Task AThirdRound_NeedsAReason()
    {
        await RequestAsync(_pm, 1, [TrackerApiFactory.Developer]);
        await RequestAsync(_pm, 1, [TrackerApiFactory.Developer]);
        Assert.True((await ListAsync(1)).NextNeedsReason);

        var refused = await RequestAsync(_pm, 1, [TrackerApiFactory.Developer], " ");

        AssertStatus(HttpStatusCode.Conflict, refused);
        Assert.Contains("needs a reason", (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        AssertRounds(2);

        AssertStatus(
            HttpStatusCode.NoContent,
            await RequestAsync(_pm, 1, [TrackerApiFactory.Developer], "The scope changed"));
        Assert.Equal(
            [(1, null), (2, null), (3, "The scope changed")],
            (await ListAsync(1)).Rounds.Select(round => (round.RoundNumber, round.Reason)));
    }

    [Fact]
    public async Task List_SaysWhoWasSentTheForm_WhoAnswered_AndWhatWasDecided()
    {
        await RequestAsync(_pm, 1, [TrackerApiFactory.Developer, TrackerApiFactory.Pm]);
        var answered = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var drafted = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        var now = DateTime.UtcNow;
        _api.Business(db =>
        {
            var round = db.RefinementRounds.IgnoreQueryFilters().Single();
            round.Decide(DomainOutcome.NoChangeNeeded, TrackerApiFactory.Developer, now);
            foreach (var assignment in db.FormAssignments.IgnoreQueryFilters().ToList())
            {
                assignment.RefinementRoundId = round.Id;
                var version = db.FormVersions.IgnoreQueryFilters().Single(v => v.Id == assignment.FormVersionId);
                var form = db.FormDefinitions.IgnoreQueryFilters().Single(f => f.Id == version.FormDefinitionId);
                var response = FormResponse.Start(assignment, version, form, "someone@example.test");
                using var answers = JsonDocument.Parse("{}");
                Assert.Null(assignment.Id == answered.Id
                    ? response.Submit(
                        answers.RootElement, now, _api.Services.GetRequiredService<ISignatureService>())
                    : response.SaveDraft(answers.RootElement, now));
                db.Add(response);
            }

            return db.SaveChanges();
        });

        var round = Assert.Single((await ListAsync(1)).Rounds);

        Assert.Equal(
            [new("developer", answered.AssignedAtUtc, now), new("pm", drafted.AssignedAtUtc, null)],
            round.Recipients);
        Assert.Equal(
            (RefinementOutcome.NoChangeNeeded, "developer", now),
            (round.Outcome, round.DecidedByName, round.DecidedAtUtc));
    }

    [Theory]
    [InlineData(new int[0], "Choose at least one person to ask.")]
    [InlineData(new[] { TrackerApiFactory.Developer, TrackerApiFactory.NotOnTheProject }, "Only members of the project can be asked.")]
    [InlineData(new[] { TrackerApiFactory.PmInB }, "Only members of the project can be asked.")]
    public async Task RequestClarification_OfNobody_OrOfSomeoneNotOnTheProject_Is400(int[] recipients, string expected)
    {
        var response = await RequestAsync(_pm, 1, recipients);

        AssertStatus(HttpStatusCode.BadRequest, response);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(expected, Assert.Single(problem!.Errors["RecipientUserIds"]));
        AssertRounds(0);
    }

    [Fact]
    public async Task RequestClarification_OutsideClarify_Is409()
    {
        AssertStatus(HttpStatusCode.Conflict, await RequestAsync(_pm, 2, [TrackerApiFactory.Developer]));

        AssertRounds(0);
    }

    [Fact]
    public async Task RequestClarification_IsForAPmOrBa()
    {
        AssertStatus(HttpStatusCode.Forbidden, await RequestAsync(_developer, 1, [TrackerApiFactory.Pm]));
        AssertRounds(0);

        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.BA];
            return db.SaveChanges();
        });
        AssertStatus(HttpStatusCode.NoContent, await RequestAsync(_developer, 1, [TrackerApiFactory.Pm]));
    }

    [Fact]
    public async Task AnItemThatIsNotThere_Is404()
    {
        AssertStatus(HttpStatusCode.NotFound, await _pm.GetAsync(Items + "/99/rounds"));
        AssertStatus(HttpStatusCode.NotFound, await RequestAsync(_pm, 99, [TrackerApiFactory.Developer]));
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task Rounds_AreHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);
        await RequestAsync(_pm, 1, [TrackerApiFactory.Developer]);

        AssertStatus(HttpStatusCode.NotFound, await outsider.GetAsync(Items + "/1/rounds"));
        AssertStatus(HttpStatusCode.NotFound, await RequestAsync(outsider, 1, [TrackerApiFactory.Developer]));
        AssertRounds(1);
    }

    private string Items => $"api/projects/{_api.ProjectA.Id}/items";

    private Task<HttpResponseMessage> RequestAsync(
        HttpClient client, int number, int[] recipients, string? reason = null) =>
        client.PostAsJsonAsync($"{Items}/{number}/rounds", new RequestClarificationRequest(recipients, reason));

    private async Task<RefinementRoundsDto> ListAsync(int number) =>
        (await _pm.GetFromJsonAsync<RefinementRoundsDto>($"{Items}/{number}/rounds"))!;

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);

    private void AssertRounds(int expected) =>
        Assert.Equal(expected, _api.Business(db => db.RefinementRounds.IgnoreQueryFilters().Count()));
}
