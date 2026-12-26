using System.Net;
using System.Net.Mail;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Notifications;

/// <summary>
/// Mails a project's people what happened to an item that they need to act on.
/// It is called once that is saved, so a mail that fails is only logged, and
/// the caller going away does not stop the rest.
/// </summary>
public sealed class Notifier(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    IMailer mailer,
    IOptions<FormLinkOptions> options,
    ILogger<Notifier> logger)
{
    /// <summary>Tells the project's PMs and BAs that dabbler raised a question, and where its form is.</summary>
    public Task ClarificationRequestedAsync(WorkItem item, RefinementRound round) => MailAsync(
        item,
        [ProjectRole.PM, ProjectRole.BA],
        exceptUserId: null,
        $"{item.Key} is blocked by a question",
        "A dabbler session cannot go on without an answer to this:",
        round.Reason!,
        $"/rounds/{round.RoundNumber}/draft",
        "Review the form that asks it");

    /// <summary>
    /// Tells the project's PMs, BAs and developers what the item did not pass,
    /// testing or an analyst's check, and that it was sent back, but for the
    /// person who sent it.
    /// </summary>
    public Task SentBackAsync(WorkItem item, string notPassed, string findings, int sentBackByUserId) => MailAsync(
        item,
        [ProjectRole.PM, ProjectRole.BA, ProjectRole.Developer],
        sentBackByUserId,
        $"{item.Key} did not pass {notPassed}",
        $"It went back to {item.Stage}. This is what was found:",
        findings,
        path: "",
        "Open the item");

    private async Task MailAsync(
        WorkItem item,
        ProjectRole[] roles,
        int? exceptUserId,
        string subject,
        string introduction,
        string details,
        string path,
        string linkText)
    {
        var url = $"{options.Value.WebBaseUrl.TrimEnd('/')}/projects/{item.ProjectId}/items/{item.Number}{path}";
        var html = $"""
            <p><strong>{WebUtility.HtmlEncode($"{item.Key} {item.Title}")}</strong></p>
            <p>{introduction}</p>
            <blockquote style="white-space: pre-wrap">{WebUtility.HtmlEncode(details)}</blockquote>
            <p><a href="{WebUtility.HtmlEncode(url)}">{linkText}</a></p>
            """;
        foreach (var email in await FindEmailsAsync(item, roles, exceptUserId))
        {
            try
            {
                await mailer.SendAsync(email, subject, html, CancellationToken.None);
            }
            catch (SmtpException ex)
            {
                logger.LogWarning(ex, "A notification about {Item} of project {ProjectId} was not mailed.", item.Key, item.ProjectId);
            }
        }
    }

    /// <summary>The addresses of the project's members who act in one of the roles and are still active.</summary>
    private async Task<List<string>> FindEmailsAsync(WorkItem item, ProjectRole[] roles, int? exceptUserId)
    {
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == item.ProjectId)
            .ToListAsync();
        var userIds = members
            .Where(m => m.UserId != exceptUserId && m.ActingRoles(members).Intersect(roles).Any())
            .Select(m => m.UserId)
            .ToList();
        return await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id) && user.IsActive && user.DeletedAt == null
                && user.OrganizationMemberships.Any(m =>
                    m.OrganizationId == item.OrganizationId && m.IsActive && m.DeletedAt == null))
            .OrderBy(user => user.Id)
            .Select(user => user.Email)
            .ToListAsync();
    }
}
