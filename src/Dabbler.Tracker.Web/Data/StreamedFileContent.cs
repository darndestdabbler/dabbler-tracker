using System.Net;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// A file that is sent as it is read, a part at a time, so that it is never
/// held whole in memory. Its length is sent ahead of it.
/// </summary>
/// <param name="file">Read from where it is to its end, and left to the caller to dispose of.</param>
/// <param name="onProgress">Told how many bytes were sent so far.</param>
internal sealed class StreamedFileContent(Stream file, Action<long>? onProgress) : HttpContent
{
    private const int PartSize = 64 * 1024;

    protected override bool TryComputeLength(out long length)
    {
        length = file.Length;
        return true;
    }

    protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
        SerializeToStreamAsync(target, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context, CancellationToken ct)
    {
        var part = new byte[PartSize];
        var sent = 0L;
        while (await ReadAsync(part, ct) is var read and > 0)
        {
            await target.WriteAsync(part.AsMemory(0, read), ct);
            onProgress?.Invoke(sent += read);
        }
    }

    /// <summary>A file in the browser can be gone by now, which is not the Api's failure.</summary>
    private async Task<int> ReadAsync(byte[] part, CancellationToken ct)
    {
        try
        {
            return await file.ReadAsync(part, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TrackerApiException("The file could not be read. Remove it and choose it again.");
        }
    }
}
