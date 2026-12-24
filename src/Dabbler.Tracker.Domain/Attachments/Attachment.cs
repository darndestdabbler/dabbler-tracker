using System.Security.Cryptography;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Domain.Attachments;

/// <summary>
/// What is known about a file that someone added to a work item, to a comment
/// or to a form response. Its bytes are kept elsewhere, at <see cref="StoragePath"/>.
/// </summary>
public class Attachment
{
    public const int MaxFileNameLength = 255;

    private Attachment()
    {
    }

    public int Id { get; private init; }

    /// <summary>The organization of the item, the comment or the response.</summary>
    public int OrganizationId { get; private init; }

    /// <summary>The item the file belongs to; null when it belongs to a comment or a response.</summary>
    public int? WorkItemId { get; private init; }

    /// <summary>The comment the file belongs to; null when it belongs to an item or a response.</summary>
    public int? CommentId { get; private init; }

    /// <summary>The response the file belongs to; null when it belongs to an item or a comment.</summary>
    public int? FormResponseId { get; private init; }

    public string FileName { get; private init; } = "";

    /// <summary>The MIME type, as the bytes show it.</summary>
    public string ContentType { get; private init; } = "";

    public int ByteSize { get; private init; }

    /// <summary>The hash of the bytes, in lower-case hex.</summary>
    public string Sha256 { get; private init; } = "";

    /// <summary>Names the stored bytes, so that no path is made from what a person typed.</summary>
    public Guid StorageId { get; private init; }

    /// <summary>The Dabbler.Security user who added the file.</summary>
    public int UploadedByUserId { get; private init; }

    public DateTime UploadedAtUtc { get; private init; }

    /// <summary>Where the bytes are in the store: under the organization's id.</summary>
    public string StoragePath => $"{OrganizationId}/{StorageId:N}";

    /// <summary>The file as an attachment of the item, or null and the reason.</summary>
    public static Attachment? ForWorkItem(
        WorkItem item, string fileName, byte[] content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(item.OrganizationId, item.Id, null, null, fileName, content, userId, uploadedAtUtc, out error);

    /// <summary>The file as an attachment of the comment, or null and the reason.</summary>
    public static Attachment? ForComment(
        Comment comment, string fileName, byte[] content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(comment.OrganizationId, null, comment.Id, null, fileName, content, userId, uploadedAtUtc, out error);

    /// <summary>The file as an attachment of the response, or null and the reason.</summary>
    public static Attachment? ForFormResponse(
        FormResponse response, string fileName, byte[] content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(response.OrganizationId, null, null, response.Id, fileName, content, userId, uploadedAtUtc, out error);

    private static Attachment? Create(
        int organizationId,
        int? workItemId,
        int? commentId,
        int? formResponseId,
        string fileName,
        byte[] content,
        int userId,
        DateTime uploadedAtUtc,
        out string? error)
    {
        var name = fileName.Split('/', '\\')[^1].Trim();
        var contentType = ContentTypeOf(content);
        error =
            name.Length is 0 or > MaxFileNameLength ? $"A file needs a name of at most {MaxFileNameLength} characters."
            : contentType is null ? $"{name} is not a PNG, JPEG, GIF or WebP image, or the JSON file of a form."
            : null;
        if (error is not null)
        {
            return null;
        }

        return new Attachment
        {
            OrganizationId = organizationId,
            WorkItemId = workItemId,
            CommentId = commentId,
            FormResponseId = formResponseId,
            FileName = name,
            ContentType = contentType!,
            ByteSize = content.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            StorageId = Guid.NewGuid(),
            UploadedByUserId = userId,
            UploadedAtUtc = uploadedAtUtc
        };
    }

    /// <summary>Null when the bytes are of no type that is accepted.</summary>
    private static string? ContentTypeOf(byte[] content)
    {
        ReadOnlySpan<byte> bytes = content;
        return bytes.StartsWith(PngSignature) ? "image/png"
            : bytes.StartsWith(JpegSignature) ? "image/jpeg"
            : bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) ? "image/gif"
            : bytes.StartsWith("RIFF"u8) && bytes.Length >= 12 && bytes[8..].StartsWith("WEBP"u8) ? "image/webp"
            : IsForm(content) ? "application/json"
            : null;
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    /// <summary>Whether this is a <c>.form.json</c> file, blank or filled in.</summary>
    private static bool IsForm(byte[] content)
    {
        try
        {
            // From a stream, because that skips a byte order mark.
            using var stream = new MemoryStream(content);
            using var json = JsonDocument.Parse(stream);
            return FormDefinitionValidator.Validate(json.RootElement).IsValid;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not JSON, or a title that is not valid Unicode.
            return false;
        }
    }
}
