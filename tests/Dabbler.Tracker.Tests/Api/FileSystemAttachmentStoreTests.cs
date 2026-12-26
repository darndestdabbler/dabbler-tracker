using System.Security.Cryptography;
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
        await _store.SaveAsync("3/abc", new MemoryStream([1, 2, 3]), CancellationToken.None);

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(_directory, "new", "3", "abc")));
    }

    [Fact]
    public async Task SaveAsync_ReturnsTheHash_AndNeverAsksForAllTheBytesAtOnce()
    {
        var bytes = new byte[5_000_000];
        new Random(1).NextBytes(bytes);
        await using var content = new WatchedStream(bytes);

        var hash = await _store.SaveAsync("3/abc", content, CancellationToken.None);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), hash);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(_directory, "new", "3", "abc")));
        Assert.InRange(content.LargestRead, 1, 1_000_000);
    }

    [Fact]
    public async Task OpenRead_GivesTheBytesBack()
    {
        await _store.SaveAsync("3/abc", new MemoryStream([1, 2, 3]), CancellationToken.None);

        await using var stream = _store.OpenRead("3/abc");

        var content = new byte[stream.Length];
        await stream.ReadExactlyAsync(content);
        Assert.Equal([1, 2, 3], content);
    }

    [Fact]
    public async Task Delete_RemovesThatFileOnly_AndAcceptsOneThatIsGone()
    {
        await _store.SaveAsync("3/abc", new MemoryStream([1]), CancellationToken.None);
        await _store.SaveAsync("3/def", new MemoryStream([2]), CancellationToken.None);

        _store.Delete("3/abc");
        _store.Delete("3/abc");
        _store.Delete("4/abc");

        Assert.Equal(["def"], Directory.GetFiles(Path.Combine(_directory, "new", "3")).Select(Path.GetFileName));
    }

    /// <summary>Notes the most bytes that were asked for in one read.</summary>
    private sealed class WatchedStream(byte[] content) : MemoryStream(content)
    {
        public int LargestRead { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            LargestRead = Math.Max(LargestRead, buffer.Length);
            return base.ReadAsync(buffer, cancellationToken);
        }

        // MemoryStream's own hands everything over in one piece.
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            var buffer = new byte[bufferSize];
            int read;
            while ((read = await ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
    }
}
