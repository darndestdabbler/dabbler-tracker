using Dabbler.Tracker.Api.Attachments;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class AttachmentLinksTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();
    private readonly AttachmentLinks _links;

    public AttachmentLinksTests() => _links = _api.Services.GetRequiredService<AttachmentLinks>();

    public void Dispose() => _api.Dispose();

    [Fact]
    public void Create_PointsToWeb_AndIsValidUntilItExpires()
    {
        var url = _links.Create(4, DateTime.UtcNow.AddMinutes(1));

        Assert.StartsWith("http://localhost:5010/attachment-links/4?", url);
        Assert.True(IsValid(4, url));
        Assert.False(IsValid(4, _links.Create(4, DateTime.UtcNow.AddMinutes(-1))));
    }

    [Fact]
    public void IsValid_ForAnotherFile_AnotherTime_OrAnotherKey_IsFalse()
    {
        var (expires, key, signature) = Read(_links.Create(4, DateTime.UtcNow.AddMinutes(1)));

        Assert.False(_links.IsValid(5, expires, key, signature));
        Assert.False(_links.IsValid(4, expires + 1, key, signature));
        Assert.False(_links.IsValid(4, expires, "unknown", signature));
        Assert.False(_links.IsValid(4, expires, key, "not a signature"));
    }

    private bool IsValid(int id, string url)
    {
        var (expires, key, signature) = Read(url);
        return _links.IsValid(id, expires, key, signature);
    }

    private static (long Expires, string Key, string Signature) Read(string url)
    {
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        return (long.Parse(query["expires"]!), query["key"]!, query["signature"]!);
    }
}
