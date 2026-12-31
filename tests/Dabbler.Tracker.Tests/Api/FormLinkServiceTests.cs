using System.Text;
using Dabbler.Security.Entities;
using Dabbler.Security.Services;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormLinkServiceTests : IDisposable
{
    private const string DeveloperEmail = "developer@example.test";

    private readonly TrackerApiFactory _api = new();
    private readonly FormAssignment _assignment;

    public FormLinkServiceTests()
    {
        _assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Send_MailsTheTokenInTheFragment_AndStoresOnlyItsHash()
    {
        var token = await SendAsync(_assignment);

        var mail = Assert.Single(_api.Mailer.Sent);
        Assert.Equal(DeveloperEmail, mail.Email);
        var url = new Uri(mail.Url);
        Assert.Equal("/form-link", url.PathAndQuery);
        Assert.Equal($"#{token}", url.Fragment);

        var link = Assert.Single(_api.Business(db => db.FormLinks.IgnoreQueryFilters().ToList()));
        Assert.Equal(new HashingService().Sha256(token), link.TokenHash);
        Assert.NotEqual(Encoding.UTF8.GetBytes(token), link.TokenHash);
        Assert.Equal(TrackerApiFactory.OrganizationA, link.OrganizationId);
        Assert.Equal(_api.ProjectA.Id, link.ProjectId);
        Assert.Equal(_assignment.Id, link.FormAssignmentId);
        Assert.Equal(TrackerApiFactory.Developer, link.UserId);
        Assert.Equal(link.IssuedAtUtc.AddDays(14), link.ExpiresAtUtc);
    }

    [Theory]
    [InlineData("6")]
    [InlineData("15")]
    public void ValidDays_OutsideSevenToFourteen_StopsTheStart(string days)
    {
        using var api = _api.WithWebHostBuilder(builder => builder.UseSetting("FormLinks:ValidDays", days));

        Assert.Throws<OptionsValidationException>(() => api.CreateClient());
    }

    [Fact]
    public async Task ValidDays_DecidesWhenALinkExpires()
    {
        using var api = _api.WithWebHostBuilder(builder => builder.UseSetting("FormLinks:ValidDays", "7"));
        using var scope = api.Services.CreateScope();

        await scope.ServiceProvider.GetRequiredService<FormLinkService>().SendAsync(_assignment, default);

        var link = Assert.Single(_api.Business(db => db.FormLinks.IgnoreQueryFilters().ToList()));
        Assert.Equal(link.IssuedAtUtc.AddDays(7), link.ExpiresAtUtc);
    }

    [Fact]
    public async Task Send_TooOften_IsRefused()
    {
        for (var i = 0; i < FormLinkService.SendsPerWindow; i++)
        {
            await SendAsync(_assignment);
        }

        Assert.Equal(FormLinkOutcome.TooMany, await UseAsync(links => links.SendAsync(_assignment, default)));
        Assert.Equal(FormLinkService.SendsPerWindow, _api.Mailer.Sent.Count);
    }

    [Fact]
    public async Task Redeem_SaysWhoAndWhatItIsFor_AsOftenAsNeeded()
    {
        var token = await SendAsync(_assignment);

        var first = await RedeemAsync(token);
        var second = await RedeemAsync(token);

        var expected = new RedeemedFormLinkDto(
            _assignment.Id, TrackerApiFactory.OrganizationA, TrackerApiFactory.Developer, DeveloperEmail);
        Assert.Equal((FormLinkOutcome.Done, expected), first);
        Assert.Equal((FormLinkOutcome.Done, expected), second);
    }

    [Fact]
    public async Task Redeem_AnUnknownToken_IsRefused()
    {
        await SendAsync(_assignment);

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync("not-a-token"));
    }

    [Fact]
    public async Task Redeem_AfterItExpires_IsRefused()
    {
        var token = await SendAsync(_assignment);
        ExpireEveryLink();

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync(token));
    }

    [Fact]
    public async Task Redeem_AfterThePersonLeftTheProject_IsRefused()
    {
        var token = await SendAsync(_assignment);
        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.UserId == TrackerApiFactory.Developer).ExecuteDelete());

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync(token));
        Assert.Equal(FormLinkOutcome.Refused, await UseAsync(links => links.SendAsync(_assignment, default)));
    }

    [Fact]
    public async Task Redeem_AfterThePersonIsDeactivated_IsRefused()
    {
        var token = await SendAsync(_assignment);
        _api.Security(db => db.AppUsers.Where(u => u.Id == TrackerApiFactory.Developer)
            .ExecuteUpdate(set => set.SetProperty(u => u.IsActive, false)));

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync(token));
    }

    [Fact]
    public async Task Redeem_AfterThePersonLeftTheOrganization_IsRefused()
    {
        var token = await SendAsync(_assignment);
        _api.Security(db => db.Set<AppUserOrganizationMembership>()
            .Where(m => m.UserId == TrackerApiFactory.Developer)
            .ExecuteUpdate(set => set.SetProperty(m => m.IsActive, false)));

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync(token));
    }

    [Fact]
    public async Task Redeem_AfterTheAssignmentPassedToSomeoneElse_IsRefused()
    {
        var token = await SendAsync(_assignment);
        _api.Business(db => db.FormAssignments.IgnoreQueryFilters()
            .ExecuteUpdate(set => set.SetProperty(a => a.UserId, TrackerApiFactory.Pm)));

        Assert.Equal((FormLinkOutcome.Refused, null), await RedeemAsync(token));
    }

    [Fact]
    public async Task Redeem_TooOften_IsRefused()
    {
        var token = await SendAsync(_assignment);
        for (var i = 0; i < FormLinkService.RedemptionsPerWindow; i++)
        {
            Assert.Equal(FormLinkOutcome.Done, (await RedeemAsync(token)).Outcome);
        }

        Assert.Equal((FormLinkOutcome.TooMany, null), await RedeemAsync(token));
    }

    [Fact]
    public async Task RequestOwn_MailsTheirOwnLink_ToSomeoneAskedForTheSameForm()
    {
        var pmsAssignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm, _assignment.FormVersionId);
        var token = await SendAsync(_assignment);
        ExpireEveryLink();

        var outcome = await RequestOwnAsync(token, " PM@example.test ");

        Assert.Equal(FormLinkOutcome.Done, outcome);
        Assert.Equal("pm@example.test", _api.Mailer.Sent[^1].Email);
        var (_, link) = await RedeemAsync(_api.Mailer.LastToken);
        Assert.Equal(pmsAssignment.Id, link!.AssignmentId);
    }

    [Fact]
    public async Task ACancelledForm_IsStillOpenedByItsLink_ButNoLinkIsSentForIt()
    {
        var token = await SendAsync(_assignment);
        _api.Business(db =>
        {
            db.FormAssignments.IgnoreQueryFilters().Single(a => a.Id == _assignment.Id)
                .Cancel(null, "Not needed", TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });

        // The page that it opens says that the form was cancelled.
        Assert.Equal(FormLinkOutcome.Done, (await RedeemAsync(token)).Outcome);
        Assert.Equal(FormLinkOutcome.Done, await RequestOwnAsync(token, "developer@example.test"));

        Assert.Single(_api.Mailer.Sent);
    }

    [Theory]
    [InlineData("other@example.test")]
    [InlineData("pm-in-b@example.test")]
    [InlineData("nobody@example.test")]
    public async Task RequestOwn_BySomeoneNotAsked_LooksTheSameAndMailsNothing(string email)
    {
        _api.AssignForm(_api.ProjectB, TrackerApiFactory.PmInB);
        var token = await SendAsync(_assignment);

        Assert.Equal(FormLinkOutcome.Done, await RequestOwnAsync(token, email));

        Assert.Single(_api.Mailer.Sent);
    }

    [Fact]
    public async Task RequestOwn_BySomeoneAskedWhoLeftTheProject_LooksTheSameAndMailsNothing()
    {
        _api.AssignForm(_api.ProjectA, TrackerApiFactory.NotOnTheProject, _assignment.FormVersionId);
        var token = await SendAsync(_assignment);

        Assert.Equal(FormLinkOutcome.Done, await RequestOwnAsync(token, "other@example.test"));

        Assert.Single(_api.Mailer.Sent);
    }

    [Fact]
    public async Task RequestOwn_WithNoRealLink_OrTooOften_IsRefused()
    {
        var token = await SendAsync(_assignment);

        Assert.Equal(FormLinkOutcome.Refused, await RequestOwnAsync("not-a-token", DeveloperEmail));
        for (var i = 0; i < FormLinkService.SendsPerWindow; i++)
        {
            Assert.Equal(FormLinkOutcome.Done, await RequestOwnAsync(token, "nobody@example.test"));
        }

        Assert.Equal(FormLinkOutcome.TooMany, await RequestOwnAsync(token, DeveloperEmail));
    }

    private async Task<string> SendAsync(FormAssignment assignment)
    {
        Assert.Equal(FormLinkOutcome.Done, await UseAsync(links => links.SendAsync(assignment, default)));
        return _api.Mailer.LastToken;
    }

    private Task<(FormLinkOutcome Outcome, RedeemedFormLinkDto? Link)> RedeemAsync(string token) =>
        UseAsync(links => links.RedeemAsync(token, default));

    private Task<FormLinkOutcome> RequestOwnAsync(string token, string email) =>
        UseAsync(links => links.RequestOwnAsync(token, email, default));

    private void ExpireEveryLink() => _api.Business(db => db.FormLinks.IgnoreQueryFilters()
        .ExecuteUpdate(set => set.SetProperty(l => l.ExpiresAtUtc, DateTime.UtcNow)));

    /// <summary>Each call in its own scope, with no user, as in a request from Web's link page.</summary>
    private async Task<T> UseAsync<T>(Func<FormLinkService, Task<T>> use)
    {
        using var scope = _api.Services.CreateScope();
        return await use(scope.ServiceProvider.GetRequiredService<FormLinkService>());
    }
}
