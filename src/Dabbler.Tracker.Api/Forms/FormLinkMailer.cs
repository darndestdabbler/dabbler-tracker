using System.Net;
using System.Net.Mail;
using Dabbler.Security.Options;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Forms;

public interface IFormLinkMailer
{
    Task SendAsync(string email, string formName, string url, DateTime expiresAtUtc, CancellationToken ct);
}

/// <summary>
/// Mails form links through the SMTP server that Dabbler.Security's settings
/// name. Its own sender only writes sign-in mail. The link is never logged.
/// </summary>
public sealed class FormLinkMailer(IOptions<DabblerSecurityOptions> options) : IFormLinkMailer
{
    public async Task SendAsync(
        string email, string formName, string url, DateTime expiresAtUtc, CancellationToken ct)
    {
        var settings = options.Value.Email;
        using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
        {
            EnableSsl = settings.SmtpEnableSsl
        };
        if (!string.IsNullOrEmpty(settings.SmtpUser))
        {
            client.Credentials = new NetworkCredential(settings.SmtpUser, settings.SmtpPassword);
        }

        var link = WebUtility.HtmlEncode(url);
        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = "A form for you to fill in",
            Body = $"""
                <p>You have been asked to fill in <strong>{WebUtility.HtmlEncode(formName)}</strong>.</p>
                <p><a href="{link}">Open the form</a></p>
                <p>The link is for you alone: opening the form also takes a 6-digit code, which we
                send to this address. You can use the link until {expiresAtUtc:d MMMM yyyy, HH:mm} UTC.</p>
                """,
            IsBodyHtml = true
        };
        message.To.Add(email);
        await client.SendMailAsync(message, ct);
    }
}
