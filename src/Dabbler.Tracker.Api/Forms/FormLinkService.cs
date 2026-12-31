using System.Buffers.Text;
using System.Net.Mail;
using System.Security.Cryptography;
using Dabbler.Security.Abstractions;
using Dabbler.Security.Data;
using Dabbler.Security.Services;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Forms;

public enum FormLinkOutcome
{
    Done,

    /// <summary>The link, or the person it is for, is not valid.</summary>
    Refused,

    /// <summary>Asked for too often; it works again after a while.</summary>
    TooMany,

    /// <summary>The project is archived, and gives out no new links.</summary>
    Archived
}

/// <summary>
/// Issues and redeems form links. Redeeming runs before anyone is signed in,
/// so the queries here ignore the organization filter: the token decides
/// which assignment, and so which organization, is meant.
/// </summary>
public sealed class FormLinkService(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    IHashingService hashing,
    IRateLimitStore rateLimits,
    IFormLinkMailer mailer,
    IOptions<FormLinkOptions> options,
    ILogger<FormLinkService> logger)
{
    // Opening a form takes two redemptions: one sends the code, and one checks
    // the link again with the code. A wrong code takes one more.
    public const int RedemptionsPerWindow = 10;
    public const int SendsPerWindow = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Mails the person who is asked a new link to their assignment.</summary>
    public async Task<FormLinkOutcome> SendAsync(FormAssignment assignment, CancellationToken ct)
    {
        var form = await (
            from version in db.FormVersions.IgnoreQueryFilters()
            join definition in db.FormDefinitions.IgnoreQueryFilters()
                on version.FormDefinitionId equals definition.Id
            where version.Id == assignment.FormVersionId
            select definition).AsNoTracking().SingleAsync(ct);

        var email = await FindEmailAsync(form.OrganizationId, form.ProjectId, assignment.UserId, ct);
        if (email is null)
        {
            return FormLinkOutcome.Refused;
        }

        if (await IsTooManyAsync($"form-link-send:{assignment.Id}", SendsPerWindow))
        {
            return FormLinkOutcome.TooMany;
        }

        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        var link = new FormLink
        {
            OrganizationId = form.OrganizationId,
            ProjectId = form.ProjectId,
            FormAssignmentId = assignment.Id,
            UserId = assignment.UserId,
            TokenHash = hashing.Sha256(token),
            IssuedAtUtc = now,
            ExpiresAtUtc = now.AddDays(options.Value.ValidDays)
        };
        db.Add(link);
        await db.SaveChangesAsync(ct);

        // After the #, because browsers never send that part to a server: the
        // token stays out of every request log and Referer header.
        var url = $"{options.Value.WebBaseUrl.TrimEnd('/')}/form-link#{token}";
        await mailer.SendAsync(email, form.Name, url, link.ExpiresAtUtc, ct);
        return FormLinkOutcome.Done;
    }

    /// <summary>
    /// Tells the person of a new assignment, which is saved already: a mail
    /// that fails does not undo it, and the caller going away does not stop it.
    /// Returns whether the link was mailed.
    /// </summary>
    public async Task<bool> NotifyAsync(FormAssignment assignment)
    {
        try
        {
            return await SendAsync(assignment, CancellationToken.None) == FormLinkOutcome.Done;
        }
        catch (SmtpException ex)
        {
            logger.LogWarning(ex, "The form link of assignment {AssignmentId} was not mailed.", assignment.Id);
            return false;
        }
    }

    /// <summary>
    /// Says whom and what the link is for. It does not prove who holds it:
    /// Web asks for the 6-digit code before it opens the assignment.
    /// </summary>
    public async Task<(FormLinkOutcome Outcome, RedeemedFormLinkDto? Link)> RedeemAsync(
        string token, CancellationToken ct)
    {
        var link = await FindAsync(token, ct);
        if (link is null || link.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return (FormLinkOutcome.Refused, null);
        }

        // Counted per link. A token has 256 random bits, so there is nothing
        // to gain by guessing at ones that do not exist.
        if (await IsTooManyAsync($"form-link-redeem:{link.Id}", RedemptionsPerWindow))
        {
            return (FormLinkOutcome.TooMany, null);
        }

        var isStillAssigned = await db.FormAssignments.IgnoreQueryFilters()
            .AnyAsync(a => a.Id == link.FormAssignmentId && a.UserId == link.UserId, ct);
        var email = await FindEmailAsync(link.OrganizationId, link.ProjectId, link.UserId, ct);
        return isStillAssigned && email is not null
            ? (FormLinkOutcome.Done,
                new RedeemedFormLinkDto(link.FormAssignmentId, link.OrganizationId, link.UserId, email))
            : (FormLinkOutcome.Refused, null);
    }

    /// <summary>
    /// For someone who holds a link that is another person's, or has expired:
    /// mails them their own if they were asked to fill in the same form. The
    /// answer is the same when they were not, so it tells nothing about who was.
    /// </summary>
    public async Task<FormLinkOutcome> RequestOwnAsync(string token, string email, CancellationToken ct)
    {
        var link = await FindAsync(token, ct);
        if (link is null)
        {
            return FormLinkOutcome.Refused;
        }

        if (await IsTooManyAsync($"form-link-request:{link.Id}", SendsPerWindow))
        {
            return FormLinkOutcome.TooMany;
        }

        if (await db.Projects.IgnoreQueryFilters().AnyAsync(p => p.Id == link.ProjectId && p.IsArchived, ct))
        {
            return FormLinkOutcome.Archived;
        }

        email = email.Trim().ToLowerInvariant();
        var userId = await security.AppUsers
            .Where(user => user.Email == email && user.DeletedAt == null)
            .Select(user => (int?)user.Id)
            .SingleOrDefaultAsync(ct);
        var own = await db.FormAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.UserId == userId && a.CancelledAtUtc == null
                && db.FormAssignments.IgnoreQueryFilters().Any(
                    linked => linked.Id == link.FormAssignmentId && linked.FormVersionId == a.FormVersionId))
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync(ct);
        if (own is not null)
        {
            await SendAsync(own, ct);
        }

        return FormLinkOutcome.Done;
    }

    private Task<FormLink?> FindAsync(string token, CancellationToken ct)
    {
        var hash = hashing.Sha256(token);
        return db.FormLinks.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(link => link.TokenHash == hash, ct);
    }

    /// <summary>The person's address, or null when they are no longer active or on the project.</summary>
    private async Task<string?> FindEmailAsync(
        int organizationId, int projectId, int userId, CancellationToken ct)
    {
        if (!await db.ProjectMembers.IgnoreQueryFilters()
                .AnyAsync(m => m.ProjectId == projectId && m.UserId == userId, ct))
        {
            return null;
        }

        return await security.AppUsers
            .Where(user => user.Id == userId && user.IsActive && user.DeletedAt == null
                && user.OrganizationMemberships.Any(m =>
                    m.OrganizationId == organizationId && m.IsActive && m.DeletedAt == null))
            .Select(user => user.Email)
            .SingleOrDefaultAsync(ct);
    }

    private async Task<bool> IsTooManyAsync(string key, int limit) =>
        await rateLimits.RecordAttemptAsync(key, Window) > limit;
}
