using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class ItemTimelineTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public ItemTimelineTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task List_MergesCommentsAndEvents_InTimeOrder_EachWithItsKind()
    {
        var item = await CreateItemAsync();
        await AddAsync(_developer, item, new("Looks good"));
        var question = await AddAsync(_pm, item, new("Which button?", AddressedToUserId: TrackerApiFactory.Developer));
        (await _pm.PostAsJsonAsync($"{item}/transition", new TransitionWorkItemRequest(
            1, WorkItemStage.Clarify, null, "Asked for often"))).EnsureSuccessStatusCode();
        await AddAsync(_pm, item, new("The one on the list", ReplyToCommentId: question));
        await AddAsync(_developer, item, new("The second", ReplyToCommentId: question));
        await AddAsync(_developer, item, new("Or the third", ReplyToCommentId: question));

        var timeline = await ListAsync(_pm, item);

        Assert.Equal(
            [
                (TimelineEntryKind.Created, "pm", null),
                (TimelineEntryKind.Comment, "developer", "Looks good"),
                (TimelineEntryKind.Question, "pm", "Which button?"),
                (TimelineEntryKind.Transitioned, "pm", null),
                (TimelineEntryKind.Comment, "pm", "The one on the list"),
                (TimelineEntryKind.Answer, "developer", "The second"),
                (TimelineEntryKind.Comment, "developer", "Or the third")
            ],
            timeline.Select(e => (e.Kind, e.UserName, e.Comment?.Text)));
        Assert.Equal(timeline.Select(e => e.AtUtc).Order(), timeline.Select(e => e.AtUtc));
        Assert.Equal(("developer", timeline[5].AtUtc),
            (timeline[2].Comment!.AddressedToName, timeline[2].Comment!.AnsweredAtUtc));
        Assert.Equal(
            (WorkItemStage.Backlog, WorkItemStage.Clarify, "Asked for often"),
            (timeline[3].FromStage, timeline[3].ToStage, timeline[3].Reason));
        Assert.All(timeline.Skip(4), reply => Assert.Equal(question, reply.Comment!.ReplyToCommentId));
    }

    [Fact]
    public async Task List_HasEachCorrectionOfAFormAboutTheItem_WithTheAnswersBeforeIt()
    {
        const string definition = """
            { "formTitle": "Export", "sections": [ { "sectionId": "s", "sectionType": "standard", "fields": [
              { "fieldId": "q1", "fieldLabel": "Which format?", "fieldType": "text" },
              { "fieldId": "q2", "fieldLabel": "How often?", "fieldType": "text" } ] } ] }
            """;
        var item = await CreateItemAsync();
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, definitionJson: definition);
        _api.Business(db => db.FormAssignments.IgnoreQueryFilters().ExecuteUpdate(
            set => set.SetProperty(a => a.WorkItemId, db.WorkItems.IgnoreQueryFilters().Single().Id)));
        (await _developer.PostAsJsonAsync(
            $"api/form-assignments/{assignment.Id}/response/submit",
            new SaveFormResponseRequest(Answers("CSV", "Daily"), null))).EnsureSuccessStatusCode();
        await CorrectAsync("JSON", "They called", null);
        await CorrectAsync("XML", "They called again", 1);

        // Every member sees it, as the rest of the timeline.
        var corrections = (await ListAsync(_developer, item)).Where(e => e.Correction is not null).ToList();

        Assert.Equal(
            [
                (TimelineEntryKind.AnswersCorrected, "pm", "They called"),
                (TimelineEntryKind.AnswersCorrected, "pm", "They called again")
            ],
            corrections.Select(e => (e.Kind, e.UserName, e.Reason)));
        Assert.All(corrections, e => Assert.Equal(
            ("Feedback", "developer"), (e.Correction!.FormName, e.Correction.PersonName)));
        Assert.Equal(
            [new("Which format?", null, "CSV", "JSON"), new("How often?", null, "Daily", "Daily")],
            corrections[0].Correction!.Answers);
        Assert.Equal(new("Which format?", null, "JSON", "XML"), corrections[1].Correction!.Answers[0]);
        Assert.DoesNotContain(await ListAsync(_pm, await CreateItemAsync()), e => e.Correction is not null);

        async Task CorrectAsync(string format, string reason, int? last) => (await _pm.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/assignments/{assignment.Id}/corrections",
            new CorrectFormRequest(Answers(format, "Daily"), reason, last))).EnsureSuccessStatusCode();

        static JsonElement Answers(string format, string frequency) => JsonSerializer.SerializeToElement(new
        {
            sections = new[]
            {
                new
                {
                    sectionId = "s",
                    fields = new[] { new { fieldId = "q1", value = format }, new { fieldId = "q2", value = frequency } }
                }
            }
        });
    }

    [Fact]
    public async Task List_SaysWhichCommentsThePersonCanChange()
    {
        var item = await CreateItemAsync();
        await AddAsync(_pm, item, new("Looks good"));
        await AddAsync(_developer, item, new("To me too"));
        var question = await AddAsync(_pm, item, new("Which button?", AddressedToUserId: TrackerApiFactory.Developer));
        await AddAsync(_pm, item, new("Which page?", AddressedToUserId: TrackerApiFactory.Developer));
        await AddAsync(_developer, item, new("The second", ReplyToCommentId: question));

        Assert.Equal(["Looks good", "Which page?"], await ChangeableAsync(_pm));
        Assert.Equal(["To me too"], await ChangeableAsync(_developer));

        async Task<IEnumerable<string>> ChangeableAsync(HttpClient client) => (await ListAsync(client, item))
            .Where(e => e.Comment is { CanChange: true }).Select(e => e.Comment!.Text);
    }

    [Fact]
    public async Task List_HasEachCommentsFiles_AndNothingOfAnotherItems()
    {
        var item = await CreateItemAsync();
        var other = await CreateItemAsync();
        await AddAsync(_pm, item, new("No picture"));
        var id = await AddAsync(_pm, item, new("See the picture"));
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), "file", "screen.png" }
        };
        (await _pm.PostAsync($"{item}/comments/{id}/attachments", form)).EnsureSuccessStatusCode();

        var comments = (await ListAsync(_developer, item)).Select(e => e.Comment).OfType<CommentDto>().ToList();

        Assert.Empty(comments[0].Attachments);
        var file = Assert.Single(comments[1].Attachments);
        Assert.Equal("screen.png", file.FileName);
        Assert.Equal(TimelineEntryKind.Created, Assert.Single(await ListAsync(_pm, other)).Kind);
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task List_ForSomeoneNotOnTheProject_Is404(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);
        var item = await CreateItemAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{item}/timeline")).StatusCode);
    }

    /// <summary>A new item of the PM's, as its address.</summary>
    private async Task<string> CreateItemAsync()
    {
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        var response = await _pm.PostAsJsonAsync(
            items, new CreateWorkItemRequest(WorkItemType.Issue, null, "Export fails", "", "", []));
        return $"{items}/{(await response.Content.ReadFromJsonAsync<WorkItemDto>())!.Number}";
    }

    private static async Task<int> AddAsync(HttpClient client, string item, AddCommentRequest request)
    {
        var response = await client.PostAsJsonAsync($"{item}/comments", request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AddedCommentDto>())!.Id;
    }

    private static async Task<List<TimelineEntryDto>> ListAsync(HttpClient client, string item) =>
        (await client.GetFromJsonAsync<List<TimelineEntryDto>>($"{item}/timeline"))!;
}
