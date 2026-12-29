using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Shared.WorkItems;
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
