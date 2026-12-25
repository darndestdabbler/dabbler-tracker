using System.Text;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Shared;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Attachments;

/// <summary>
/// Makes and checks links that open one attachment without signing in, for
/// whoever holds them, until they expire. They point to Web, because nothing
/// outside reaches the Api.
/// </summary>
public sealed class AttachmentLinks(ISignatureService signatures, IOptions<FormLinkOptions> options)
{
    public static readonly TimeSpan ValidFor = TimeSpan.FromDays(7);

    public string Create(int attachmentId, DateTime expiresAtUtc)
    {
        var expires = new DateTimeOffset(expiresAtUtc).ToUnixTimeSeconds();
        var signature = Uri.EscapeDataString(signatures.Sign(SignedBytes(attachmentId, expires)));
        return $"{options.Value.WebBaseUrl.TrimEnd('/')}/{WebRoutes.AttachmentLinks}/{attachmentId}"
            + $"?expires={expires}&key={signatures.ActiveKeyId}&signature={signature}";
    }

    /// <summary>Whether <see cref="Create"/> made a link with these values, and it has not expired.</summary>
    public bool IsValid(int attachmentId, long expires, string key, string signature) =>
        expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            && signatures.Verify(SignedBytes(attachmentId, expires), signature, key);

    // The key signs form responses too, which are JSON objects: this is none.
    private static byte[] SignedBytes(int attachmentId, long expires) =>
        Encoding.UTF8.GetBytes($"attachment-link:{attachmentId}:{expires}");
}
