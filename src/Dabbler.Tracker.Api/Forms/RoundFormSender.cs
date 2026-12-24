using System.Net.Mail;
using System.Text.Json;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>Publishes the form of a refinement round, and mails the people it asks their links.</summary>
public sealed class RoundFormSender(
    TrackerDbContext db, DabblerSecurityDbContext security, FormLinkService links, ILogger<RoundFormSender> logger)
{
    /// <summary>
    /// Publishes the definition as the first version of a form of its own, and
    /// has <paramref name="ask"/> make the round's assignments for it. All of
    /// it is saved or nothing, in several saves, because each part needs the id
    /// of the one before.
    /// </summary>
    public async Task<FormVersion> PublishAsync(
        WorkItem item,
        FormPurpose purpose,
        JsonElement definition,
        int userId,
        Action<FormVersion> ask,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The form's name is what the mail and the recipient's page call it.
        var title = FormDefinitionValidator.Validate(definition).Title!;
        var form = new FormDefinition
        {
            OrganizationId = item.OrganizationId,
            ProjectId = item.ProjectId,
            Name = title.Length <= FormDefinition.MaxNameLength ? title : title[..FormDefinition.MaxNameLength]
        };
        db.Add(form);
        await db.SaveChangesAsync(ct);

        var version = FormVersion.Publish(form, 1, purpose, definition, userId, DateTime.UtcNow, out _)!;
        db.Add(version);
        await db.SaveChangesAsync(ct);

        ask(version);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);
        return version;
    }

    /// <summary>
    /// Mails each person the round asks their link, and says who got it. The
    /// caller going away does not stop it: the form is sent already, and cannot
    /// be sent again.
    /// </summary>
    public async Task<List<SentFormDto>> MailAsync(RefinementRound round, FormVersion version)
    {
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => round.RecipientUserIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, CancellationToken.None);
        var sent = new List<SentFormDto>();
        foreach (var assignment in round.Assignments)
        {
            sent.Add(new SentFormDto(
                names[assignment.UserId],
                new FormAssignmentDto(
                    assignment.Id, version.FormDefinitionId, version.VersionNumber, assignment.UserId),
                await MailAsync(assignment)));
        }

        return sent;
    }

    private async Task<bool> MailAsync(FormAssignment assignment)
    {
        try
        {
            return await links.SendAsync(assignment, CancellationToken.None) == FormLinkOutcome.Done;
        }
        catch (SmtpException ex)
        {
            logger.LogWarning(ex, "The form link of assignment {AssignmentId} was not mailed.", assignment.Id);
            return false;
        }
    }
}
