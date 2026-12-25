using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has ISS-1, ISS-2 and ISS-3; project B has ISS-1.</summary>
public sealed class ItemLinksControllerTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly HttpClient _pmInB;

    public ItemLinksControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
    }

    public async Task InitializeAsync()
    {
        foreach (var title in new[] { "Export fails", "Export is slow", "No header" })
        {
            await CreateItemAsync(_pm, _api.ProjectA, title);
        }

        await CreateItemAsync(_pmInB, _api.ProjectB, "In B");
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _pmInB.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Add_LinksTwoItems_WhichBothShowIt_AndNeitherChanges()
    {
        var before = await _pm.GetStringAsync(Items + "/1") + await _pm.GetStringAsync(Items + "/2");

        AssertStatus(HttpStatusCode.NoContent, await AddAsync(_developer, 1, ItemLinkType.Blocks, 2));

        var fromSource = Assert.Single(await ListAsync(1));
        var fromTarget = Assert.Single(await ListAsync(2));
        Assert.Equal(
            new ItemLinkDto(
                fromSource.Id, ItemLinkType.Blocks, true, 2, "ISS-2", "Export is slow", WorkItemStage.Backlog),
            fromSource);
        Assert.Equal(
            new ItemLinkDto(
                fromSource.Id, ItemLinkType.Blocks, false, 1, "ISS-1", "Export fails", WorkItemStage.Backlog),
            fromTarget);
        Assert.Empty(await ListAsync(3));
        Assert.Equal(before, await _pm.GetStringAsync(Items + "/1") + await _pm.GetStringAsync(Items + "/2"));
    }

    [Fact]
    public async Task Add_ASecondLinkOfTheSameType_InEitherDirection_Is409()
    {
        await AddAsync(_pm, 1, ItemLinkType.Duplicates, 2);

        AssertStatus(HttpStatusCode.Conflict, await AddAsync(_pm, 1, ItemLinkType.Duplicates, 2));
        AssertStatus(HttpStatusCode.Conflict, await AddAsync(_pm, 2, ItemLinkType.Duplicates, 1));
        AssertStatus(HttpStatusCode.NoContent, await AddAsync(_pm, 1, ItemLinkType.RelatesTo, 2));
        AssertStatus(HttpStatusCode.NoContent, await AddAsync(_pm, 1, ItemLinkType.Duplicates, 3));

        Assert.Equal([(ItemLinkType.Duplicates, 2), (ItemLinkType.RelatesTo, 2), (ItemLinkType.Duplicates, 3)],
            (await ListAsync(1)).Select(link => (link.Type, link.Number)));
    }

    [Theory]
    [InlineData(1, "An item cannot be linked to itself.")]
    [InlineData(99, "The project has no item with this number.")]
    public async Task Add_ToTheItemItself_OrToNone_Is400(int target, string expected)
    {
        var response = await AddAsync(_pm, 1, ItemLinkType.RelatesTo, target);

        AssertStatus(HttpStatusCode.BadRequest, response);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(expected, Assert.Single(problem!.Errors["TargetNumber"]));
        AssertLinks(0);
    }

    [Fact]
    public async Task Add_AgainstAndChanges_LinkToARequirement_AndToAnythingElse_Are400()
    {
        await CreateItemAsync(_pm, _api.ProjectA, "Export", WorkItemType.Requirement);
        await CreateItemAsync(_pm, _api.ProjectA, "Export to CSV", WorkItemType.Requirement);

        AssertStatus(HttpStatusCode.NoContent, await AddAsync(_developer, 1, ItemLinkType.Against, 4));
        AssertStatus(HttpStatusCode.NoContent, await AddAsync(_developer, 5, ItemLinkType.Changes, 4));
        AssertStatus(HttpStatusCode.BadRequest, await AddAsync(_developer, 1, ItemLinkType.Against, 2));
        AssertStatus(HttpStatusCode.BadRequest, await AddAsync(_developer, 1, ItemLinkType.Changes, 4));

        Assert.Equal(
            [(ItemLinkType.Against, false, "ISS-1"), (ItemLinkType.Changes, false, "REQ-5")],
            (await ListAsync(4)).Select(link => (link.Type, link.IsFromHere, link.Key)));
    }

    [Fact]
    public async Task Add_WithoutAType_Is400() => AssertStatus(
        HttpStatusCode.BadRequest, await _pm.PostAsJsonAsync($"{Items}/1/links", new { targetNumber = 2 }));

    [Fact]
    public async Task Remove_TakesTheLinkAway_FromEitherItem_ButNotFromAnother()
    {
        await AddAsync(_pm, 1, ItemLinkType.Blocks, 2);
        var id = Assert.Single(await ListAsync(1)).Id;

        AssertStatus(HttpStatusCode.NotFound, await _pm.DeleteAsync($"{Items}/3/links/{id}"));
        AssertLinks(1);

        AssertStatus(HttpStatusCode.NoContent, await _developer.DeleteAsync($"{Items}/2/links/{id}"));
        AssertLinks(0);
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task Links_AreHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);
        await AddAsync(_pm, 1, ItemLinkType.Blocks, 2);
        var id = Assert.Single(await ListAsync(1)).Id;

        AssertStatus(HttpStatusCode.NotFound, await outsider.GetAsync($"{Items}/1/links"));
        AssertStatus(HttpStatusCode.NotFound, await AddAsync(outsider, 1, ItemLinkType.Blocks, 3));
        AssertStatus(HttpStatusCode.NotFound, await outsider.DeleteAsync($"{Items}/1/links/{id}"));
        AssertLinks(1);
    }

    [Fact]
    public async Task AnotherOrganizationsLink_IsNotRemoved_ThroughAnItemOfOnesOwn()
    {
        await AddAsync(_pm, 1, ItemLinkType.Blocks, 2);
        var id = Assert.Single(await ListAsync(1)).Id;

        AssertStatus(
            HttpStatusCode.NotFound,
            await _pmInB.DeleteAsync($"api/projects/{_api.ProjectB.Id}/items/1/links/{id}"));
        AssertLinks(1);
    }

    private string Items => $"api/projects/{_api.ProjectA.Id}/items";

    private static async Task CreateItemAsync(
        HttpClient client, Project project, string title, WorkItemType type = WorkItemType.Issue) =>
        (await client.PostAsJsonAsync(
            $"api/projects/{project.Id}/items",
            new CreateWorkItemRequest(type, null, title, "", "", []))).EnsureSuccessStatusCode();

    private Task<HttpResponseMessage> AddAsync(HttpClient client, int source, ItemLinkType type, int target) =>
        client.PostAsJsonAsync($"{Items}/{source}/links", new AddItemLinkRequest(type, target));

    private async Task<List<ItemLinkDto>> ListAsync(int number) =>
        (await _pm.GetFromJsonAsync<List<ItemLinkDto>>($"{Items}/{number}/links"))!;

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);

    private void AssertLinks(int expected) =>
        Assert.Equal(expected, _api.Business(db => db.ItemLinks.IgnoreQueryFilters().Count()));
}
