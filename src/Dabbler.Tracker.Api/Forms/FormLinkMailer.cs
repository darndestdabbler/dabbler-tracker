using System.Net;
using Dabbler.Tracker.Api.Notifications;

namespace Dabbler.Tracker.Api.Forms;

public interface IFormLinkMailer
{
    Task SendAsync(string email, string formName, string url, DateTime expiresAtUtc, CancellationToken ct);
}

/// <summary>Writes the mail that carries a form link. The link is never logged.</summary>
public sealed class FormLinkMailer(IMailer mailer) : IFormLinkMailer
{
    public Task SendAsync(
        string email, string formName, string url, DateTime expiresAtUtc, CancellationToken ct) =>
        mailer.SendAsync(
            email,
            "A form for you to fill in",
            $"""
                <p>You have been asked to fill in <strong>{WebUtility.HtmlEncode(formName)}</strong>.</p>
                <p><a href="{WebUtility.HtmlEncode(url)}">Open the form</a></p>
                <p>The link is for you alone: opening the form also takes a 6-digit code, which we
                send to this address. You can use the link until {expiresAtUtc:d MMMM yyyy, HH:mm} UTC.</p>
                """,
            ct);
}
