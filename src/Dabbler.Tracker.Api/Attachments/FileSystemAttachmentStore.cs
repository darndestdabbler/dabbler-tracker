using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Attachments;

/// <summary>Keeps each attachment as a file, in a folder for each organization.</summary>
public sealed class FileSystemAttachmentStore(IOptions<AttachmentOptions> options) : IAttachmentStore
{
    public async Task<string> SaveAsync(string path, Stream content, CancellationToken ct)
    {
        var file = FileAt(path);
        file.Directory!.Create();
        using var sha256 = SHA256.Create();
        await using (var hashing = new CryptoStream(file.Create(), sha256, CryptoStreamMode.Write))
        {
            await content.CopyToAsync(hashing, ct);
        }

        return Convert.ToHexStringLower(sha256.Hash!);
    }

    public Stream OpenRead(string path) => FileAt(path).OpenRead();

    public void Delete(string path)
    {
        var file = FileAt(path);
        if (file.Exists)
        {
            file.Delete();
        }
    }

    private FileInfo FileAt(string path) => new(Path.Combine(options.Value.Directory, path));
}
