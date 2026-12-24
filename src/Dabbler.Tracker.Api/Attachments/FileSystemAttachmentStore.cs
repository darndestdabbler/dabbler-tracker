using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Attachments;

/// <summary>Keeps each attachment as a file, in a folder for each organization.</summary>
public sealed class FileSystemAttachmentStore(IOptions<AttachmentOptions> options) : IAttachmentStore
{
    public async Task SaveAsync(string path, byte[] content, CancellationToken ct)
    {
        var file = FileAt(path);
        file.Directory!.Create();
        await File.WriteAllBytesAsync(file.FullName, content, ct);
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
