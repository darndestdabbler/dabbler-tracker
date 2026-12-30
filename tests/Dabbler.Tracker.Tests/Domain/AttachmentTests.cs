using System.Text;
using System.Text.Json;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class AttachmentTests
{
    private const string Form = """{"formTitle":"Intake","sections":[{"sectionId":"a"}]}""";

    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];

    private static readonly byte[] Webm = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x82, 0x84, .. "webm"u8];

    private static byte[] Mp4(string brand) => [0, 0, 0, 0x18, .. "ftyp"u8, .. Encoding.ASCII.GetBytes(brand), 0];

    private static readonly WorkItem Item = WorkItem.Create(
        new Project { OrganizationId = 3, Name = "Website" }, WorkItemType.Issue, 1, 1, null,
        new WorkItemContent("Export fails", "", "", []), 10, Now, out _)!;

    [Fact]
    public void ForWorkItem_DescribesTheFile_UnderTheItemsOrganization()
    {
        var attachment = Attachment.ForWorkItem(Item, "screen.png", new MemoryStream(Png), 10, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((3, Item.Id, null), (attachment.OrganizationId, attachment.WorkItemId, attachment.FormResponseId));
        Assert.Equal(("screen.png", "image/png", 9), (attachment.FileName, attachment.ContentType, attachment.ByteSize));
        Assert.Equal((10, Now), (attachment.UploadedByUserId, attachment.UploadedAtUtc));
        Assert.Equal($"3/{attachment.StorageId:N}", attachment.StoragePath);
    }

    [Fact]
    public void ForComment_DescribesTheFile_UnderTheCommentsOrganization()
    {
        var comment = Comment.Create(Item, "See the picture", null, 10, Now);

        var attachment = Attachment.ForComment(comment, "screen.png", new MemoryStream(Png), 10, Now, out _)!;

        Assert.Equal(
            (3, null, comment.Id, null),
            (attachment.OrganizationId, attachment.WorkItemId, attachment.CommentId, attachment.FormResponseId));
    }

    [Fact]
    public void ForFormResponse_DescribesTheFile_UnderTheResponsesOrganization()
    {
        var form = new FormDefinition { OrganizationId = 4, ProjectId = 1, Name = "Feedback" };
        using var definition = JsonDocument.Parse(Form);
        var version = FormVersion.Publish(form, 1, FormPurpose.Verify, definition.RootElement, 10, Now, out _)!;
        var assignment = new FormAssignment
        {
            OrganizationId = 4,
            FormVersionId = 1,
            UserId = 11,
            AssignedByUserId = 10,
            AssignedAtUtc = Now
        };
        var response = FormResponse.Start(assignment, version, form, "ann@example.test");

        var attachment = Attachment.ForFormResponse(response, "screen.png", new MemoryStream(Png), 11, Now, out _)!;

        Assert.Equal((4, null, response.Id), (attachment.OrganizationId, attachment.WorkItemId, attachment.FormResponseId));
    }

    [Fact]
    public void MarkStored_KeepsTheHashOfTheStoredBytes()
    {
        var attachment = Create(Png)!;
        Assert.Equal("", attachment.Sha256);

        attachment.MarkStored("abc123");

        Assert.Equal("abc123", attachment.Sha256);
    }

    [Fact]
    public void ForWorkItem_LeavesTheStreamAtItsStart_ToBeStored()
    {
        foreach (var bytes in new[] { Png, Webm, Encoding.UTF8.GetBytes(Form) })
        {
            using var content = new MemoryStream(bytes);

            Assert.NotNull(Attachment.ForWorkItem(Item, "file", content, 10, Now, out _));

            Assert.Equal(0, content.Position);
        }
    }

    [Fact]
    public void IsRecording_IsTrueOfRecordingsOnly()
    {
        Assert.True(Attachment.IsRecording(new MemoryStream(Webm)));
        Assert.True(Attachment.IsRecording(new MemoryStream(Mp4("isom"))));
        Assert.False(Attachment.IsRecording(new MemoryStream(Png)));
        Assert.False(Attachment.IsRecording(new MemoryStream()));
    }

    public static TheoryData<byte[], string?> Contents => new()
    {
        { Png, "image/png" },
        { [0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg" },
        { "GIF87a"u8.ToArray(), "image/gif" },
        { "GIF89a"u8.ToArray(), "image/gif" },
        { "RIFF1234WEBP"u8.ToArray(), "image/webp" },
        { Encoding.UTF8.GetBytes(Form), "application/json" },
        { [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Form)], "application/json" },
        { Mp4("isom"), "video/mp4" },
        { Mp4("mp42"), "video/mp4" },
        { Webm, "video/webm" },
        { Mp4("qt  "), null },
        { Mp4("heic"), null },
        { "\0\0\0\u0018ftyp"u8.ToArray(), null },
        { [0x1A, 0x45, 0xDF, 0xA3, 0x42, 0x82, 0x88, .. "matroska"u8], null },
        { [], null },
        { "RIFF1234WAVE"u8.ToArray(), null },
        { "RIFF"u8.ToArray(), null },
        { "<svg onload='alert(1)'/>"u8.ToArray(), null },
        { "{\"a\":1}"u8.ToArray(), null },
        { "[]"u8.ToArray(), null },
        { "{\"formTitle\":\"\\ud800\",\"sections\":[1]}"u8.ToArray(), null }
    };

    [Theory]
    [MemberData(nameof(Contents))]
    public void ContentType_ComesFromTheBytes_AndAnyOtherTypeIsRefused(byte[] content, string? expected) =>
        Assert.Equal(expected, Create(content)?.ContentType);

    [Theory]
    [InlineData("C:\\pictures\\screen.png", "screen.png")]
    [InlineData("../../screen.png", "screen.png")]
    [InlineData(" screen.png ", "screen.png")]
    [InlineData("pictures/", null)]
    [InlineData(" ", null)]
    public void FileName_IsKeptWithoutItsFolder_AndIsNeeded(string fileName, string? expected) =>
        Assert.Equal(expected, Create(Png, fileName)?.FileName);

    [Fact]
    public void FileName_HasAMaximumLength()
    {
        Assert.NotNull(Create(Png, new string('a', 255)));
        Assert.Null(Create(Png, new string('a', 256)));
    }

    private static Attachment? Create(byte[] content, string fileName = "file")
    {
        var attachment = Attachment.ForWorkItem(Item, fileName, new MemoryStream(content), 10, Now, out var error);
        Assert.Equal(attachment is null, error is not null);
        return attachment;
    }
}
