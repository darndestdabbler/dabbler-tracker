using System.Globalization;
using System.Net;
using System.Net.Mail;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Notifications;

/// <summary>
/// Mails a project's people what happened to an item that they need to act on, a
/// person that an item was assigned to them, and a person that their answers
/// were corrected or that a form was cancelled. It is called once that is saved, so a mail that fails is
/// only logged, and the caller going away does not stop the rest.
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

    /// <summary>Tells the item's assignee that it is theirs, by whom, and by when if there is a due date.</summary>
    public async Task AssignedAsync(WorkItem item, int assignedByUserId)
    {
        var assignedBy = await security.AppUsers.Where(user => user.Id == assignedByUserId)
            .Select(user => user.DisplayName).SingleAsync();
        var due = item.DueDate is { } date
            ? $"<p>It is due on {date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.</p>"
            : "";
        var html = $"""
            <p><strong>{WebUtility.HtmlEncode($"{item.Key} {item.Title}")}</strong></p>
            <p>{WebUtility.HtmlEncode(assignedBy)} assigned this item to you.</p>
            {due}
            <p><a href="{WebUtility.HtmlEncode(UrlOf($"/projects/{item.ProjectId}/items/{item.Number}"))}">Open the item</a></p>
            """;
        await SendAsync(
            await FindEmailsAsync(item.OrganizationId, [item.AssigneeUserId!.Value]),
            $"{item.Key} is assigned to you",
            html,
            item.Key,
            item.ProjectId);
    }

    /// <summary>
    /// Tells the person who submitted the form that their answers were
    /// corrected, by whom and why. The last correction is the one that is told.
    /// </summary>
    public async Task AnswersCorrectedAsync(FormResponse response, string formName)
    {
        var correction = response.Corrections[^1];
        var correctedBy = await security.AppUsers.Where(user => user.Id == correction.UserId)
            .Select(user => user.DisplayName).SingleAsync();
        var html = $"""
            <p>{WebUtility.HtmlEncode(correctedBy)} corrected the answers that you submitted in
            <strong>{WebUtility.HtmlEncode(formName)}</strong>. This is why:</p>
            <blockquote style="white-space: pre-wrap">{WebUtility.HtmlEncode(correction.Reason)}</blockquote>
            <p>What you submitted is kept as you signed it. If the correction is not what you meant,
            tell {WebUtility.HtmlEncode(correctedBy)}.</p>
            <p><a href="{WebUtility.HtmlEncode(UrlOf($"/assignments/{response.FormAssignmentId}"))}">Open the form</a></p>
            """;
        await SendAsync(
            await FindEmailsAsync(response.OrganizationId, [response.UserId]),
            "Your answers were corrected",
            html,
            $"the form assignment {response.FormAssignmentId}",
            response.ProjectId);
    }

    /// <summary>Tells the person who was asked that they need not fill the form in any more, by whom that was decided and why.</summary>
    public async Task FormCancelledAsync(FormAssignment assignment, FormDefinition form)
    {
        var cancelledBy = await security.AppUsers.Where(user => user.Id == assignment.CancelledByUserId)
            .Select(user => user.DisplayName).SingleAsync();
        var html = $"""
            <p>{WebUtility.HtmlEncode(cancelledBy)} cancelled the form <strong>{WebUtility.HtmlEncode(form.Name)}</strong>,
            which you were asked to fill in. This is why:</p>
            <blockquote style="white-space: pre-wrap">{WebUtility.HtmlEncode(assignment.CancellationReason)}</blockquote>
            <p>You need not do anything. The link that you were sent takes no answers any more.</p>
            """;
        await SendAsync(
            await FindEmailsAsync(form.OrganizationId, [assignment.UserId]),
            "A form was cancelled",
            html,
            $"the form assignment {assignment.Id}",
            form.ProjectId);
    }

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
        var url = UrlOf($"/projects/{item.ProjectId}/items/{item.Number}{path}");
        var html = $"""
            <p><strong>{WebUtility.HtmlEncode($"{item.Key} {item.Title}")}</strong></p>
            <p>{introduction}</p>
            <blockquote style="white-space: pre-wrap">{WebUtility.HtmlEncode(details)}</blockquote>
            <p><a href="{WebUtility.HtmlEncode(url)}">{linkText}</a></p>
            """;
        await SendAsync(
            await FindEmailsAsync(item, roles, exceptUserId), subject, html, item.Key, item.ProjectId);
    }

    private string UrlOf(string path) => options.Value.WebBaseUrl.TrimEnd('/') + path;

    private async Task SendAsync(List<string> emails, string subject, string html, string about, int projectId)
    {
        foreach (var email in emails)
        {
            try
            {
                await mailer.SendAsync(email, subject, html, CancellationToken.None);
            }
            catch (SmtpException ex)
            {
                logger.LogWarning(ex, "A notification about {About} of project {ProjectId} was not mailed.", about, projectId);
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
        return await FindEmailsAsync(item.OrganizationId, userIds);
    }

    /// <summary>The addresses of those of these people who are still active in the organization.</summary>
    private Task<List<string>> FindEmailsAsync(int organizationId, List<int> userIds) =>
        security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id) && user.IsActive && user.DeletedAt == null
                && user.OrganizationMemberships.Any(m =>
                    m.OrganizationId == organizationId && m.IsActive && m.DeletedAt == null))
            .OrderBy(user => user.Id)
            .Select(user => user.Email)
            .ToListAsync();
}
