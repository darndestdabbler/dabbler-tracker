using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class DeploymentTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Project Website = new() { Id = 3, OrganizationId = 1, Name = "Website" };

    private static readonly DeploymentDetails Details = new(
        DeploymentEnvironment.Test, " https://test.example.com/ ", " 1.4.2 ", " 78DD8EE ", Now.AddHours(-1));

    [Fact]
    public void Record_KeepsTheDetails_AndAddsItToTheHistoryOfEachItem()
    {
        WorkItem[] items = [Item(Website, 12), Item(Website, 13)];
        var rowVersion = items[0].RowVersion;

        var deployment = Deployment.Record(Website, Details, items, 11, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((1, 3, 11), (deployment.OrganizationId, deployment.ProjectId, deployment.RecordedByUserId));
        Assert.Equal(
            (DeploymentEnvironment.Test, "https://test.example.com/", "1.4.2", "78dd8ee", Now.AddHours(-1)),
            (deployment.Environment, deployment.Url, deployment.BuildVersion, deployment.CommitSha,
                deployment.DeployedAtUtc));
        Assert.Equal(items, deployment.Items);
        Assert.All(items, item =>
        {
            var deployed = item.Events[^1];
            Assert.Equal(
                (WorkItemEventKind.Deployed, "Build 1.4.2 to Test", 11, Now),
                (deployed.Kind, deployed.Reason, deployed.UserId, deployed.AtUtc));
        });
        Assert.Equal(rowVersion, items[0].RowVersion);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Record_WithoutAnAddress_KeepsNone(string? url)
    {
        var deployment = Deployment.Record(
            Website, Details with { Url = url }, [Item(Website, 12)], 11, Now, out var error)!;

        Assert.Null(error);
        Assert.Null(deployment.Url);
    }

    [Fact]
    public void Record_WithWrongDetails_IsRefused_AndAddsNoHistory()
    {
        var item = Item(Website, 12);
        var elsewhere = Item(new Project { Id = 4, OrganizationId = 1, Name = "Shop" }, 1);

        const string url = "The URL needs to be a full http or https address.";
        AssertRefused(url, Details with { Url = "test.example.com" }, item);
        AssertRefused(url, Details with { Url = "/test" }, item);
        AssertRefused(url, Details with { Url = "javascript:alert(1)" }, item);
        AssertRefused(
            "A commit is named by its SHA: 7 to 64 hexadecimal digits.", Details with { CommitSha = "latest" }, item);
        AssertRefused(
            "The time of the deployment is in the future.", Details with { DeployedAtUtc = Now.AddSeconds(1) }, item);
        AssertRefused("A deployment needs the items it carries.", Details);
        AssertRefused("A deployment carries only items of its own project.", Details, item, elsewhere);
        Assert.Single(item.Events);

        static void AssertRefused(string expected, DeploymentDetails details, params WorkItem[] items)
        {
            Assert.Null(Deployment.Record(Website, details, items, 11, Now, out var error));
            Assert.Equal(expected, error);
        }
    }

    private static WorkItem Item(Project project, int number) => WorkItem.Create(
        project, WorkItemType.Issue, number, 1, null, new WorkItemContent("Export", "", "", []), 10, Now, out _)!;
}
