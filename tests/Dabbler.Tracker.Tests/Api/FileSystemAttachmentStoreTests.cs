using Dabbler.Tracker.Api.Attachments;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FileSystemAttachmentStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tracker-store-").FullName;
    private readonly FileSystemAttachmentStore _store;

    public FileSystemAttachmentStoreTests() =>
        _store = new(Options.Create(new AttachmentOptions { Directory = Path.Combine(_directory, "new") }));

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task SaveAsync_KeepsTheBytes_InTheOrganizationsFolder()
    {
        await _store.SaveAsync("3/abc", [1, 2, 3], CancellationToken.None);

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(_directory, "new", "3", "abc")));
    }

    [Fact]
    public async Task OpenRead_GivesTheBytesBack()
    {
        await _store.SaveAsync("3/abc", [1, 2, 3], CancellationToken.None);

        await using var stream = _store.OpenRead("3/abc");

        var content = new byte[stream.Length];
        await stream.ReadExactlyAsync(content);
        Assert.Equal([1, 2, 3], content);
    }

    [Fact]
    public async Task Delete_RemovesThatFileOnly_AndAcceptsOneThatIsGone()
    {
        await _store.SaveAsync("3/abc", [1], CancellationToken.None);
        await _store.SaveAsync("3/def", [2], CancellationToken.None);

        _store.Delete("3/abc");
        _store.Delete("3/abc");
        _store.Delete("4/abc");

        Assert.Equal(["def"], Directory.GetFiles(Path.Combine(_directory, "new", "3")).Select(Path.GetFileName));
    }
}
