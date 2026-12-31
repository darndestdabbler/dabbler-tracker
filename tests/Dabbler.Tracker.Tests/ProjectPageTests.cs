using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Security.Authorization;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ProjectPageTests : BunitContext, IAsyncLifetime
{
    private const string Project = "api/projects/7";
    private const string Members = "api/projects/7/members";

    private readonly FakeTrackerApi _api = new();

    public ProjectPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        ShowProjectTo(ProjectRole.PM);
        _api.Answer($"GET {Members}", new List<ProjectMemberDto>
        {
            new(10, "Ann", "ann@example.test", [ProjectRole.PM]),
            new(11, "Dev", "dev@example.test", [ProjectRole.Developer])
        });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's checkbox and dialog services can only be disposed of
    // asynchronously, and xUnit would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void Members_AreShown_WithTheirRoles()
    {
        var page = RenderPage();

        Assert.Equal("Website", page.Find("h1").TextContent);
        Assert.Equal("/projects/7/items/new", page.Find("[data-testid=new-item]").GetAttribute("href"));
        Assert.Equal("/projects/7/baseline", page.Find("[data-testid=baseline]").GetAttribute("href"));
        Assert.Equal("/projects/7/board", page.Find("[data-testid=work-items]").GetAttribute("href"));
        Assert.Equal("/projects/7/api-tokens", page.Find("[data-testid=api-tokens]").GetAttribute("href"));
        Assert.Equal("/projects/7/assignments", page.Find("[data-testid=assignments]").GetAttribute("href"));
        Assert.Equal(["Ann", "Dev"], page.FindAll("tbody tr td:first-child").Select(cell => cell.TextContent));
        Assert.True(Box(page, "Dev: Developer").HasAttribute("checked"));
        Assert.False(Box(page, "Dev: End user").HasAttribute("checked"));
    }

    [Fact]
    public void AMemberWhoIsNotAPm_CanChangeNothing()
    {
        ShowProjectTo(ProjectRole.Developer);

        var page = RenderPage();

        Assert.NotEmpty(page.FindAll("tbody tr"));
        Assert.Empty(page.FindAll("form"));
        Assert.Empty(page.FindAll("button"));
        Assert.Empty(page.FindAll("[data-testid=api-tokens]"));
        Assert.Empty(page.FindAll("[data-testid=assignments]"));
        Assert.All(page.FindAll("input"), box => Assert.True(box.HasAttribute("disabled")));
    }

    [Fact]
    public void ASystemAdminWhoIsNotAPm_IsLedToTheAssignments_AndChangesNothing()
    {
        ShowProjectTo(ProjectRole.Developer);
        AddAuthorization().SetAuthorized("admin").SetRoles(BakedInRoles.SystemAdmin);
        var signedIn = Services.GetRequiredService<AuthenticationStateProvider>().GetAuthenticationStateAsync();

        var page = Render<ProjectPage>(parameters => parameters
            .Add(p => p.ProjectId, 7)
            .AddCascadingValue(signedIn));

        Assert.Single(page.FindAll("[data-testid=assignments]"));
        Assert.Empty(page.FindAll("[data-testid=api-tokens]"));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public void ADeveloperWhoServesAsPm_ManagesTheProject_AndThePageSaysWhy()
    {
        Assert.Empty(RenderPage().FindAll("[data-testid=developers-serve-as-pm]"));
        _api.Answer($"GET {Project}", new ProjectDto(
            7, "Website", false, [ProjectRole.Developer], [ProjectRole.PM, ProjectRole.Developer], true));
        _api.Answer($"GET {Members}", new List<ProjectMemberDto>
        {
            new(11, "Dev", "dev@example.test", [ProjectRole.Developer])
        });

        var page = RenderPage();

        Assert.Contains("no PM", page.Find("[data-testid=developers-serve-as-pm]").TextContent);
        Assert.False(Box(page, "Dev: PM").HasAttribute("checked"));
        Assert.False(Box(page, "Dev: PM").HasAttribute("disabled"));
        Assert.Single(page.FindAll("[data-testid=rename]"));
        Assert.Single(page.FindAll("[data-testid=api-tokens]"));
    }

    [Fact]
    public void AProjectTheApiRefuses_ShowsOnlyTheReason()
    {
        _api.Answer($"GET {Project}", status: HttpStatusCode.NotFound);

        var page = RenderPage();

        Assert.Contains("not found", Error(page));
        Assert.Empty(page.FindAll("h1"));
    }

    [Fact]
    public async Task Rename_SendsTheNewName()
    {
        _api.Answer($"PUT {Project}", status: HttpStatusCode.NoContent);
        var page = RenderPage();

        await page.Find("#project-name").InputAsync("Intranet");
        await page.Find("[data-testid=rename]").SubmitAsync();

        Assert.Contains($$"""PUT {{Project}} {"name":"Intranet"}""", _api.Requests);
    }

    [Theory]
    [InlineData("Archive", true)]
    [InlineData("Cancel", false)]
    public async Task Archive_AsksFirst(string answer, bool archives)
    {
        _api.Answer($"POST {Project}/archive", status: HttpStatusCode.NoContent);
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage();

        var archiving = Button(page, "Archive").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await Button(dialogs, answer).ClickAsync(new());
        await archiving;

        Assert.Equal(archives, _api.Requests.Contains($"POST {Project}/archive"));
    }

    [Theory]
    [InlineData(ProjectRole.PM, "until you restore it", true)]
    [InlineData(ProjectRole.Developer, "until a PM of the project restores it", false)]
    public void AnArchivedProject_SaysSo_AndOffersNoChange_ButForAPmToRestoreIt(
        ProjectRole role, string notice, bool restores)
    {
        ShowProjectTo(role, isArchived: true);

        var page = RenderPage();

        Assert.Single(page.FindAll("[data-testid=archived]"));
        Assert.Contains(notice, page.Find("[data-testid=archived-notice]").TextContent);
        Assert.Equal(restores ? ["Restore"] : [], page.FindAll("button").Select(button => button.TextContent.Trim()));
        Assert.Empty(page.FindAll("[data-testid=rename], [data-testid=add-member], [data-testid=new-item]"));
        Assert.All(page.FindAll("[data-testid=members] input"), box => Assert.True(box.HasAttribute("disabled")));
    }

    [Fact]
    public async Task Restore_BringsTheProjectBack()
    {
        ShowProjectTo(ProjectRole.PM, isArchived: true);
        _api.Answer($"POST {Project}/restore", status: HttpStatusCode.NoContent);
        var page = RenderPage();
        ShowProjectTo(ProjectRole.PM);

        await Button(page, "Restore").ClickAsync(new());

        Assert.Contains($"POST {Project}/restore", _api.Requests);
        Assert.Empty(page.FindAll("[data-testid=archived], [data-testid=archived-notice]"));
        Assert.Single(page.FindAll("[data-testid=rename]"));
    }

    [Fact]
    public async Task AddMember_SendsTheEmailAndRoles_AndClearsTheForm()
    {
        _api.Answer($"POST {Members}", status: HttpStatusCode.NoContent);
        var page = RenderPage();
        Assert.True(Button(page, "Add member").HasAttribute("disabled"));

        await page.Find("#new-member-email").InputAsync("new@example.test");
        await page.FindAll("[data-testid=add-member] input[type=checkbox]")[1].ChangeAsync(true);
        await page.Find("[data-testid=add-member]").SubmitAsync();

        Assert.Contains($$"""POST {{Members}} {"email":"new@example.test","roles":["BA"]}""", _api.Requests);
        Assert.Equal("", page.Find("#new-member-email").GetAttribute("value") ?? "");
    }

    [Fact]
    public async Task AddMember_WhenRefused_ShowsTheReason_AndKeepsTheForm()
    {
        _api.Refuse($"POST {Members}", HttpStatusCode.Conflict,
            new { detail = "This person is already on the project." });
        var page = RenderPage();

        await page.Find("#new-member-email").InputAsync("dev@example.test");
        await page.FindAll("[data-testid=add-member] input[type=checkbox]")[1].ChangeAsync(true);
        await page.Find("[data-testid=add-member]").SubmitAsync();

        Assert.Contains("already on the project", Error(page));
        Assert.Equal("dev@example.test", page.Find("#new-member-email").GetAttribute("value"));
    }

    [Fact]
    public async Task TickingARole_AddsItToTheMembersRoles()
    {
        _api.Answer($"PUT {Members}/11", status: HttpStatusCode.NoContent);
        var page = RenderPage();

        await Box(page, "Dev: BA").ChangeAsync(true);

        Assert.Contains($$"""PUT {{Members}}/11 {"roles":["Developer","BA"]}""", _api.Requests);
    }

    [Fact]
    public async Task UntickingARole_WhenRefused_ShowsTheReason_AndTicksItAgain()
    {
        _api.Refuse($"PUT {Members}/10", HttpStatusCode.Conflict, new { detail = "A project needs at least one PM or developer." });
        var page = RenderPage();

        await Box(page, "Ann: PM").ChangeAsync(false);

        Assert.Contains("at least one PM", Error(page));
        Assert.True(Box(page, "Ann: PM").HasAttribute("checked"));
    }

    [Fact]
    public async Task RemovingYourself_LeavesNothingOfTheProjectOnThePage()
    {
        _api.Answer($"DELETE {Members}/10", status: HttpStatusCode.NoContent);
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage();
        _api.Answer($"GET {Project}", status: HttpStatusCode.NotFound);

        var removing = page.Find("button[aria-label='Remove Ann']").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await Button(dialogs, "Remove").ClickAsync(new());
        await removing;

        Assert.Contains($"DELETE {Members}/10", _api.Requests);
        Assert.Empty(page.FindAll("h1"));
    }

    private void ShowProjectTo(ProjectRole role, bool isArchived = false) =>
        _api.Answer($"GET {Project}", new ProjectDto(7, "Website", isArchived, [role], [role], false));

    private IRenderedComponent<ProjectPage> RenderPage() =>
        Render<ProjectPage>(parameters => parameters.Add(p => p.ProjectId, 7));

    private static IElement Box(IRenderedComponent<ProjectPage> page, string label) =>
        page.Find($"input[aria-label='{label}']");

    private static IElement Button<T>(IRenderedComponent<T> component, string label)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        component.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static string Error(IRenderedComponent<ProjectPage> page) =>
        page.Find("[data-testid=error]").TextContent;
}
