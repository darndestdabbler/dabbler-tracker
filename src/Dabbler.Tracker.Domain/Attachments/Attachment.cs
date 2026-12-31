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

    public bool IsImage => ContentType.StartsWith("image/");

    /// <summary>Whether the file is a screen recording.</summary>
    public bool IsVideo => ContentType.StartsWith("video/");

    public int ByteSize { get; private init; }

    /// <summary>The hash of the bytes, in lower-case hex; empty until they are stored.</summary>
    public string Sha256 { get; private set; } = "";

    /// <summary>Names the stored bytes, so that no path is made from what a person typed.</summary>
    public Guid StorageId { get; private init; }

    /// <summary>The Dabbler.Security user who added the file.</summary>
    public int UploadedByUserId { get; private init; }

    public DateTime UploadedAtUtc { get; private init; }

    /// <summary>Where the bytes are in the store: under the organization's id.</summary>
    public string StoragePath => $"{OrganizationId}/{StorageId:N}";

    /// <summary>Notes the hash that the store computed while it wrote the bytes.</summary>
    public void MarkStored(string sha256) => Sha256 = sha256;

    /// <summary>The file as an attachment of the item, or null and the reason.</summary>
    public static Attachment? ForWorkItem(
        WorkItem item, string fileName, Stream content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(item.OrganizationId, item.Id, null, null, fileName, content, userId, uploadedAtUtc, out error);

    /// <summary>The file as an attachment of the comment, or null and the reason.</summary>
    public static Attachment? ForComment(
        Comment comment, string fileName, Stream content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(comment.OrganizationId, null, comment.Id, null, fileName, content, userId, uploadedAtUtc, out error);

    /// <summary>The file as an attachment of the response, or null and the reason.</summary>
    public static Attachment? ForFormResponse(
        FormResponse response, string fileName, Stream content, int userId, DateTime uploadedAtUtc, out string? error) =>
        Create(response.OrganizationId, null, null, response.Id, fileName, content, userId, uploadedAtUtc, out error);

    private static Attachment? Create(
        int organizationId,
        int? workItemId,
        int? commentId,
        int? formResponseId,
        string fileName,
        Stream content,
        int userId,
        DateTime uploadedAtUtc,
        out string? error)
    {
        var name = fileName.Split('/', '\\')[^1].Trim();
        var contentType = ContentTypeOf(content);
        error =
            name.Length is 0 or > MaxFileNameLength ? $"A file needs a name of at most {MaxFileNameLength} characters."
            : contentType is null ? $"{name} is not a PNG, JPEG, GIF or WebP image, an MP4 or WebM recording, or the JSON file of a form."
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
            ByteSize = checked((int)content.Length),
            StorageId = Guid.NewGuid(),
            UploadedByUserId = userId,
            UploadedAtUtc = uploadedAtUtc
        };
    }

    /// <summary>Whether the content is a screen recording, which may be larger than any other file.</summary>
    public static bool IsRecording(Stream content) => RecordingTypeOf(ReadStart(content)) is not null;

    /// <summary>Null when the bytes are of no type that is accepted. The stream is back at its start afterwards.</summary>
    private static string? ContentTypeOf(Stream content)
    {
        ReadOnlySpan<byte> bytes = ReadStart(content);
        return bytes.StartsWith(PngSignature) ? "image/png"
            : bytes.StartsWith(JpegSignature) ? "image/jpeg"
            : bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) ? "image/gif"
            : bytes.StartsWith("RIFF"u8) && bytes.Length >= 12 && bytes[8..].StartsWith("WEBP"u8) ? "image/webp"
            : RecordingTypeOf(bytes) ?? (IsForm(content) ? "application/json" : null);
    }

    private static string? RecordingTypeOf(ReadOnlySpan<byte> start) =>
        IsMp4(start) ? "video/mp4"
        : start.StartsWith(EbmlSignature) && start.IndexOf(WebmDocType) > 0 ? "video/webm"
        : null;

    /// <summary>
    /// The brand tells MP4 from the other files that start the same way, such
    /// as QuickTime recordings and HEIC images.
    /// </summary>
    private static bool IsMp4(ReadOnlySpan<byte> start)
    {
        if (start.Length < 12 || !start[4..].StartsWith("ftyp"u8))
        {
            return false;
        }

        var brand = start[8..12];
        return brand.StartsWith("iso"u8) || brand.StartsWith("mp4"u8)
            || brand.SequenceEqual("avc1"u8) || brand.SequenceEqual("M4V "u8);
    }

    /// <summary>The first bytes, enough to tell the type of any file but a form.</summary>
    private static byte[] ReadStart(Stream content)
    {
        var start = new byte[64];
        content.Position = 0;
        var length = content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        content.Position = 0;
        return start[..length];
    }

    /// <summary>What WebM and Matroska files start with.</summary>
    private static ReadOnlySpan<byte> EbmlSignature => [0x1A, 0x45, 0xDF, 0xA3];

    /// <summary>The element of their header that says the file is WebM.</summary>
    private static ReadOnlySpan<byte> WebmDocType => [0x42, 0x82, 0x84, 0x77, 0x65, 0x62, 0x6D];

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    /// <summary>Whether this is a <c>.form.json</c> file, blank or filled in.</summary>
    private static bool IsForm(Stream content)
    {
        try
        {
            // From the stream, because that skips a byte order mark.
            using var json = JsonDocument.Parse(content);
            return FormDefinitionValidator.Validate(json.RootElement).IsValid;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not JSON, or a title that is not valid Unicode.
            return false;
        }
        finally
        {
            content.Position = 0;
        }
    }
}
