using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

public sealed class DirectedQuestionsTests : IDisposable
{
    private const int Pm = TrackerApiFactory.Pm;
    private const int Developer = TrackerApiFactory.Developer;

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public DirectedQuestionsTests()
    {
        _pm = _api.CreateClientFor(Pm);
        _developer = _api.CreateClientFor(Developer);
    }

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task ACommentAddressedToAMember_IsAQuestion_WhichChangesNothingOnTheItem()
    {
        var item = await CreateItemAsync();
        var before = await _pm.GetStringAsync(Url(item));

        await AddAsync(_pm, item, new("Which button?", AddressedToUserId: Developer));

        var question = Assert.Single(Stored());
        Assert.Equal((Developer, null), (question.AddressedToUserId, question.AnsweredAtUtc));
        Assert.Equal(before, await _pm.GetStringAsync(Url(item)));
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(999)]
    public async Task AQuestion_ToSomeoneNotOnTheProject_Is400(int userId)
    {
        var item = await CreateItemAsync();

        var response = await PostAsync(_pm, item, new("Which button?", AddressedToUserId: userId));

        await AssertInvalidAsync("AddressedToUserId", "Only a member of the project can be asked.", response);
        Assert.Empty(Stored());
    }

    [Fact]
    public async Task OnlyTheAskedPersonsFirstReply_AnswersTheQuestion()
    {
        var item = await CreateItemAsync();
        var question = await AddAsync(_pm, item, new("Which button?", AddressedToUserId: Developer));

        await AddAsync(_pm, item, new("The one on the list", ReplyToCommentId: question));
        Assert.Null(Stored()[0].AnsweredAtUtc);

        // Not a reply, so it answers nothing.
        await AddAsync(_developer, item, new("Looking"));
        Assert.Null(Stored()[0].AnsweredAtUtc);

        await AddAsync(_developer, item, new("The second", ReplyToCommentId: question));
        await AddAsync(_developer, item, new("Or the third", ReplyToCommentId: question));

        var stored = Stored();
        Assert.Equal(stored[3].AtUtc, stored[0].AnsweredAtUtc);
        Assert.Equal([null, question, null, question, question], stored.Select(c => c.ReplyToCommentId));
    }

    [Fact]
    public async Task AReply_ToWhatIsNoQuestionOfTheItem_Is400()
    {
        var item = await CreateItemAsync();
        var other = await CreateItemAsync();
        var comment = await AddAsync(_pm, item, new("Looks good"));
        var question = await AddAsync(_pm, other, new("Which button?", AddressedToUserId: Developer));

        await AssertInvalidAsync("ReplyToCommentId", "Only a question can be replied to.",
            await PostAsync(_developer, item, new("Thanks", ReplyToCommentId: comment)));
        await AssertInvalidAsync("ReplyToCommentId", "The item has no such question.",
            await PostAsync(_developer, item, new("The second", ReplyToCommentId: question)));
        await AssertInvalidAsync("AddressedToUserId", "A reply is not addressed to anyone.",
            await PostAsync(_developer, other, new("And you?", AddressedToUserId: Pm, ReplyToCommentId: question)));
        Assert.Equal(2, Stored().Count);
    }

    [Fact]
    public async Task AQuestionWithAReply_AndTheReply_CannotBeChanged()
    {
        var item = await CreateItemAsync();
        var question = await AddAsync(_pm, item, new("Which button?", AddressedToUserId: Developer));
        var reply = await AddAsync(_developer, item, new("The second", ReplyToCommentId: question));

        HttpResponseMessage[] responses =
        [
            await _pm.PutAsJsonAsync($"{Url(item)}/comments/{question}", new EditCommentRequest("Which page?")),
            await _pm.DeleteAsync($"{Url(item)}/comments/{question}"),
            await _developer.PutAsJsonAsync($"{Url(item)}/comments/{reply}", new EditCommentRequest("The first")),
            await _developer.DeleteAsync($"{Url(item)}/comments/{reply}")
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        Assert.Equal(["Which button?", "The second"], Stored().Select(c => c.Text));
    }

    [Fact]
    public async Task AnOpenQuestion_GatesNoStageMove()
    {
        var item = await CreateItemAsync();
        await AddAsync(_pm, item, new("Which button?", AddressedToUserId: Developer));

        var response = await _pm.PostAsJsonAsync($"{Url(item)}/transition", new TransitionWorkItemRequest(
            item.RowVersion, WorkItemStage.Clarify, null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task QuestionsForMe_ListsTheItems_WithAQuestionThePersonHasNotAnswered()
    {
        var asked = await CreateItemAsync();
        var askedToo = await CreateItemAsync();
        await CreateItemAsync();
        var question = await AddAsync(_pm, asked, new("Which button?", AddressedToUserId: Developer));
        await AddAsync(_pm, askedToo, new("Which page?", AddressedToUserId: Developer));

        Assert.Equal("ISS-1 ISS-2", await QuestionsForMeAsync(_developer));
        Assert.Equal("", await QuestionsForMeAsync(_pm));

        // Someone else's reply leaves it open.
        await AddAsync(_pm, asked, new("On the list", ReplyToCommentId: question));
        Assert.Equal("ISS-1 ISS-2", await QuestionsForMeAsync(_developer));

        await AddAsync(_developer, asked, new("The second", ReplyToCommentId: question));
        Assert.Equal("ISS-2", await QuestionsForMeAsync(_developer));
    }

    private string Items => $"api/projects/{_api.ProjectA.Id}/items";

    private string Url(WorkItemDto item) => $"{Items}/{item.Number}";

    private async Task<WorkItemDto> CreateItemAsync() => await ReadAsync<WorkItemDto>(await _pm.PostAsJsonAsync(
        Items, new CreateWorkItemRequest(WorkItemType.Issue, null, "Export fails", "", "", [])));

    private Task<HttpResponseMessage> PostAsync(HttpClient client, WorkItemDto item, AddCommentRequest request) =>
        client.PostAsJsonAsync($"{Url(item)}/comments", request);

    private async Task<int> AddAsync(HttpClient client, WorkItemDto item, AddCommentRequest request) =>
        (await ReadAsync<AddedCommentDto>(await PostAsync(client, item, request))).Id;

    private async Task<string> QuestionsForMeAsync(HttpClient client) => string.Join(" ",
        (await client.GetFromJsonAsync<List<WorkItemSummaryDto>>($"{Items}?QuestionsForMe=true"))!.Select(i => i.Key));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task AssertInvalidAsync(string field, string expected, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(expected, Assert.Single(problem!.Errors[field]));
    }

    private List<Comment> Stored() =>
        _api.Business(db => db.Comments.IgnoreQueryFilters().AsNoTracking().OrderBy(c => c.Id).ToList());
}
