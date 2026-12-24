using System.Net;
using System.Security.Claims;
using Bunit;
using Dabbler.Security.Entities;
using Dabbler.Security.Services;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>From opening a form link in Web to the limited session it grants.</summary>
public sealed class FormLinkRedemptionTests : BunitContext, IAsyncLifetime
{
    private const string Token = "the-token";
    private const string Redeem = "POST api/form-links/redeem";
    private const string RequestOwn = "POST api/form-links/request-own";
    private const int AnnId = 7;
    private const int AssignmentId = 5;

    private readonly FakeTrackerApi _api = new();
    private readonly MailedCodes _codes = new();

    public FormLinkRedemptionTests()
    {
        Services.AddMudServices();
        Services.AddMemoryCache();
        Services.AddSingleton(new TrackerApiClient(_api));
        Services.AddSingleton<IMagicLinkService>(_codes);
        JSInterop.Mode = JSRuntimeMode.Loose;

        _api.Answer(Redeem, new RedeemedFormLinkDto(AssignmentId, 1, AnnId, "ann@example.test"));
        _api.Answer(RequestOwn, status: HttpStatusCode.NoContent);
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void OpeningTheLink_UsesNothing_AndClearsTheTokenFromTheAddress()
    {
        var page = OpenLink();

        Assert.NotEmpty(page.FindAll("[data-testid=send-code]"));
        Assert.Empty(_api.Requests);
        Assert.Empty(_codes.SentTo);
        Assert.Equal("http://localhost/form-link", Navigation.Uri);
    }

    [Fact]
    public void WithoutALink_ThereIsNothingToOpen()
    {
        Navigation.NavigateTo("/form-link?token=from-the-code-mail");

        var page = Render<FormLinkPage>();

        Assert.NotEmpty(page.FindAll("[data-testid=no-link]"));
        Assert.Empty(page.FindAll("button"));
    }

    [Fact]
    public async Task AskingForTheCode_MailsTheLinksOwnAddress_AndShowsOnlyPartOfIt()
    {
        var page = OpenLink();

        await SendCodeAsync(page);

        Assert.Equal($$"""{{Redeem}} {"token":"{{Token}}"}""", Assert.Single(_api.Requests));
        Assert.Equal(["ann@example.test"], _codes.SentTo);
        Assert.Contains("a***@example.test", page.Find("[data-testid=code-sent]").TextContent);
        Assert.DoesNotContain("ann@example.test", page.Markup);
    }

    [Fact]
    public async Task AForwardedLink_WithoutTheCode_IsRefused()
    {
        var page = OpenLink();
        await SendCodeAsync(page);

        await EnterCodeAsync(page, "000000");

        Assert.Contains("wrong or has expired", Error(page));
        Assert.Equal("http://localhost/form-link", Navigation.Uri);
    }

    [Fact]
    public async Task ACodeThatProvesAnotherPerson_IsRefused()
    {
        _codes.ProvesUserId = AnnId + 1;
        var page = OpenLink();
        await SendCodeAsync(page);

        await EnterCodeAsync(page, MailedCodes.Code);

        Assert.Contains("wrong or has expired", Error(page));
        Assert.Equal("http://localhost/form-link", Navigation.Uri);
    }

    [Fact]
    public async Task ALinkThatStoppedBeingValid_IsRefused_EvenWithTheCode()
    {
        var page = OpenLink();
        await SendCodeAsync(page);
        _api.Refuse(Redeem, HttpStatusCode.NotFound, new { detail = "This form link is not valid, or has expired." });

        await EnterCodeAsync(page, MailedCodes.Code);

        Assert.Equal("This form link is not valid, or has expired.", Error(page));
        Assert.Equal("http://localhost/form-link", Navigation.Uri);
    }

    [Fact]
    public async Task WhenTheMailFails_ThePageSaysSo()
    {
        _codes.IsDown = true;
        var page = OpenLink();

        await SendCodeAsync(page);

        Assert.Contains("Something went wrong", Error(page));
    }

    [Fact]
    public async Task WhenTheCodeIsNotAccepted_ThePageDoesNotSayItWasSent()
    {
        _codes.Accepts = false;
        var page = OpenLink();

        await SendCodeAsync(page);

        Assert.Contains("could not be sent", Error(page));
        Assert.Empty(page.FindAll("[data-testid=code-sent]"));
    }

    [Fact]
    public async Task ANewCode_IsRefused_WhenTheLinkWasUsedTooOften()
    {
        var page = OpenLink();
        await SendCodeAsync(page);
        _api.Refuse(Redeem, HttpStatusCode.TooManyRequests, new { detail = "This link was used too often." });

        await page.Find("[data-testid=resend-code]").ClickAsync(new());

        Assert.Contains("too often", Error(page));
        Assert.Single(_codes.SentTo);
    }

    [Fact]
    public async Task TheRightCode_GoesOnToTheSession_WithoutTheToken()
    {
        var page = OpenLink();
        await SendCodeAsync(page);

        await EnterCodeAsync(page, MailedCodes.Code);

        Assert.StartsWith("http://localhost/form-link/complete?ticket=", Navigation.Uri);
        Assert.DoesNotContain(Token, Navigation.Uri);
    }

    [Fact]
    public async Task NotYou_AsksTheApiForTheirOwnLink_AndPromisesNothing()
    {
        var page = OpenLink();

        await page.Find("[data-testid=not-you]").ClickAsync(new());
        await page.Find("#form-link-email").InputAsync(new() { Value = "bob@example.test" });
        await page.Find("[data-testid=request-own]").SubmitAsync(new());

        Assert.Equal(
            $$"""{{RequestOwn}} {"token":"{{Token}}","email":"bob@example.test"}""", Assert.Single(_api.Requests));
        Assert.StartsWith("If bob@example.test was asked", page.Find("[data-testid=own-requested]").TextContent.Trim());
        Assert.Empty(_codes.SentTo);
    }

    [Fact]
    public async Task TheSession_IsForTheOneAssignment_WithNoneOfThePersonsRoles()
    {
        using var api = new TrackerApiFactory();
        api.Security(db =>
        {
            db.Add(new AppUserRole
            {
                UserId = TrackerApiFactory.Developer,
                Role = new AppRole { Name = "SystemAdmin" }
            });
            return db.SaveChanges();
        });
        using var scope = api.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<IUserSessionContextService>();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var signIns = new SignIns();
        var ticket = TicketFor(new FormLinkSignIn(
            TrackerApiFactory.Developer, TrackerApiFactory.OrganizationA, AssignmentId));

        var result = await CompleteAsync(ticket, signIns, sessions);

        Assert.Equal($"/assignments/{AssignmentId}", result.Url);
        var (user, properties) = Assert.Single(signIns.All);
        Assert.Equal(TrackerApiFactory.Developer.ToString(), user.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(AssignmentId.ToString(), user.FindFirstValue(FormLinkSession.AssignmentClaimType));
        Assert.Empty(user.FindAll(ClaimTypes.Role));
        Assert.False(properties!.AllowRefresh);

        // The person's full sign-in opens the projects page; this session does not.
        var full = await sessions.CreatePrincipalAsync(TrackerApiFactory.Developer);
        Assert.True((await authorization.AuthorizeAsync(full!, "DabblerPage:/projects")).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(user, "DabblerPage:/projects")).Succeeded);

        // The ticket worked once.
        Assert.Equal("/form-link", (await CompleteAsync(ticket, signIns, sessions)).Url);
        Assert.Single(signIns.All);
    }

    [Fact]
    public async Task TheSession_IsNotGranted_WithoutATicket_OrToSomeoneDeactivated()
    {
        using var api = new TrackerApiFactory();
        api.Security(db => db.AppUsers.Where(u => u.Id == TrackerApiFactory.Developer)
            .ExecuteUpdate(set => set.SetProperty(u => u.IsActive, false)));
        using var scope = api.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<IUserSessionContextService>();
        var signIns = new SignIns();
        var ticket = TicketFor(new FormLinkSignIn(
            TrackerApiFactory.Developer, TrackerApiFactory.OrganizationA, AssignmentId));

        Assert.Equal("/form-link", (await CompleteAsync(null, signIns, sessions)).Url);
        Assert.Equal("/form-link", (await CompleteAsync(ticket, signIns, sessions)).Url);
        Assert.Empty(signIns.All);
    }

    [Theory]
    [InlineData("5")]
    [InlineData(null)]
    public async Task CallsToTheApi_CarryTheSessionsLimit_WhenItHasOne(string? assignmentId)
    {
        var claims = assignmentId is null
            ? Array.Empty<Claim>()
            : [new Claim(FormLinkSession.AssignmentClaimType, assignmentId)];
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        using var handler = new FormLinkSessionHandler(new HttpContextAccessor { HttpContext = context });
        handler.InnerHandler = new FakeTrackerApi();
        using var client = new HttpMessageInvoker(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://api.test/api/me");

        using var response = await client.SendAsync(request, default);

        Assert.Equal(
            assignmentId,
            request.Headers.TryGetValues(ApiHeaders.FormAssignmentId, out var values) ? values.Single() : null);
    }

    private IRenderedComponent<FormLinkPage> OpenLink()
    {
        Navigation.NavigateTo($"/form-link#{Token}");
        return Render<FormLinkPage>();
    }

    private static Task SendCodeAsync(IRenderedComponent<FormLinkPage> page) =>
        page.Find("[data-testid=send-code]").ClickAsync(new());

    private static async Task EnterCodeAsync(IRenderedComponent<FormLinkPage> page, string code)
    {
        await page.Find("#form-link-code").InputAsync(new() { Value = code });
        await page.Find("[data-testid=check-code]").SubmitAsync(new());
    }

    private static string Error(IRenderedComponent<FormLinkPage> page) =>
        page.Find("[data-testid=error]").TextContent.Trim();

    private string TicketFor(FormLinkSignIn signIn) =>
        FormLinkSession.Prepare(Services.GetRequiredService<IMemoryCache>(), signIn).Split('=')[1];

    private async Task<RedirectHttpResult> CompleteAsync(
        string? ticket, SignIns signIns, IUserSessionContextService sessions)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<IAuthenticationService>(signIns)
                .BuildServiceProvider()
        };
        return Assert.IsType<RedirectHttpResult>(await FormLinkSession.CompleteAsync(
            ticket, http, Services.GetRequiredService<IMemoryCache>(), sessions));
    }

    /// <summary>Stands in for Dabbler.Security's code flow: mails one known code.</summary>
    private sealed class MailedCodes : IMagicLinkService
    {
        public const string Code = "123456";

        public List<string> SentTo { get; } = [];

        public int ProvesUserId { get; set; } = AnnId;

        public bool IsDown { get; set; }

        public bool Accepts { get; set; } = true;

        public Task<MagicLinkIssueResult> IssueAsync(
            string email, string baseVerifyUrl, string? ipAddress, CancellationToken ct)
        {
            if (IsDown)
            {
                throw new InvalidOperationException("No mail server.");
            }

            if (Accepts)
            {
                SentTo.Add(email);
            }

            return Task.FromResult(new MagicLinkIssueResult(Accepts));
        }

        public Task<MagicLinkVerifyResult> VerifyByCodeAsync(string email, string code, CancellationToken ct) =>
            Task.FromResult(code == Code && SentTo.Contains(email)
                ? new MagicLinkVerifyResult(true, false, ProvesUserId, email)
                : new MagicLinkVerifyResult(false, false, null, null, "Invalid or expired code"));

        public Task<MagicLinkVerifyResult> VerifyByTokenAsync(string token, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    /// <summary>Keeps each sign-in in place of writing a cookie.</summary>
    private sealed class SignIns : IAuthenticationService
    {
        public List<(ClaimsPrincipal User, AuthenticationProperties? Properties)> All { get; } = [];

        public Task SignInAsync(
            HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            All.Add((principal, properties));
            return Task.CompletedTask;
        }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            throw new NotSupportedException();

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            throw new NotSupportedException();

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            throw new NotSupportedException();

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            throw new NotSupportedException();
    }
}
