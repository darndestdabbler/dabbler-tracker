using System.Net;
using System.Net.Mail;
using Dabbler.Security.Options;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Notifications;

public interface IMailer
{
    Task SendAsync(string email, string subject, string html, CancellationToken ct);
}

/// <summary>
/// Mails through the SMTP server that Dabbler.Security's settings name. Its
/// own sender only writes sign-in mail.
/// </summary>
public sealed class SmtpMailer(IOptions<DabblerSecurityOptions> options) : IMailer
{
    public async Task SendAsync(string email, string subject, string html, CancellationToken ct)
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

        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = subject,
            Body = html,
            IsBodyHtml = true
        };
        message.To.Add(email);
        await client.SendMailAsync(message, ct);
    }
}
