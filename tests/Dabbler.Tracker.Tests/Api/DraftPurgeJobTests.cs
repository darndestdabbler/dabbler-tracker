using System.Text.Json;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.Signing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class DraftPurgeJobTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task PurgeAsync_DeletesTheOldDraftsOfEveryOrganization_AndNothingElse()
    {
        Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 181);
        Respond(_api.ProjectB, TrackerApiFactory.PmInB, daysAgo: 181);
        var recent = Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 179);
        var submitted = Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 181, submit: true);

        await Job().PurgeAsync(CancellationToken.None);

        Assert.Equal([recent, submitted], StoredIds());
    }

    [Fact]
    public async Task PurgeAsync_KeepsDraftsForTheConfiguredDays()
    {
        _api.Services.GetRequiredService<IOptions<DraftOptions>>().Value.RetentionDays = 30;
        Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 31);
        var recent = Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 29);

        await Job().PurgeAsync(CancellationToken.None);

        Assert.Equal([recent], StoredIds());
    }

    [Fact]
    public async Task PurgeAsync_DeletesTheFilesOfThoseDrafts_AndNoOthers()
    {
        await AttachAsync(Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 181));
        await AttachAsync(Respond(_api.ProjectB, TrackerApiFactory.PmInB, daysAgo: 181));
        var recent = await AttachAsync(Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 179));
        var submitted = await AttachAsync(
            Respond(_api.ProjectA, TrackerApiFactory.Developer, daysAgo: 181, submit: true));

        await Job().PurgeAsync(CancellationToken.None);

        string[] kept = [recent, submitted];
        Assert.Equal(kept.Order(), _api.StoredFiles().Order());
        Assert.Equal(
            kept,
            _api.Business(db => db.Attachments.IgnoreQueryFilters().OrderBy(a => a.Id).ToList())
                .Select(a => a.StoragePath));
    }

    /// <summary>Adds a file to the response, and returns where its bytes are.</summary>
    private async Task<string> AttachAsync(int responseId)
    {
        byte[] content = [0xFF, 0xD8, 0xFF];
        var path = _api.Business(db =>
        {
            var response = db.FormResponses.IgnoreQueryFilters().Single(r => r.Id == responseId);
            var attachment = Attachment.ForFormResponse(
                response, "screen.jpg", new MemoryStream(content), response.UserId, DateTime.UtcNow, out _)!;
            db.Add(attachment);
            db.SaveChanges();
            return attachment.StoragePath;
        });
        await _api.Services.GetRequiredService<IAttachmentStore>().SaveAsync(
            path, new MemoryStream(content), CancellationToken.None);
        return path;
    }

    /// <summary>The job as the Api hosts it.</summary>
    private DraftPurgeJob Job() =>
        _api.Services.GetServices<IHostedService>().OfType<DraftPurgeJob>().Single();

    private int Respond(Project project, int userId, int daysAgo, bool submit = false)
    {
        var assignment = _api.AssignForm(project, userId);
        return _api.Business(db =>
        {
            var version = db.FormVersions.IgnoreQueryFilters().Single(v => v.Id == assignment.FormVersionId);
            var form = db.FormDefinitions.IgnoreQueryFilters().Single(f => f.Id == version.FormDefinitionId);
            var response = FormResponse.Start(assignment, version, form, "someone@example.test");
            using var answers = JsonDocument.Parse("{}");
            var savedAt = DateTime.UtcNow.AddDays(-daysAgo);
            Assert.Null(submit
                ? response.Submit(answers.RootElement, savedAt, new FakeSignatures())
                : response.SaveDraft(answers.RootElement, savedAt));
            db.Add(response);
            db.SaveChanges();
            return response.Id;
        });
    }

    private List<int> StoredIds() => _api.Business(db =>
        db.FormResponses.IgnoreQueryFilters().OrderBy(r => r.Id).Select(r => r.Id).ToList());

    private sealed class FakeSignatures : ISignatureService
    {
        public string ActiveKeyId => "key";

        public string Sign(ReadOnlySpan<byte> canonicalPayload) => "signature";

        public bool Verify(ReadOnlySpan<byte> canonicalPayload, string signatureBase64, string keyId) => true;

        public SigningJwk GetActivePublicKeyJwk() => throw new NotSupportedException();

        public IReadOnlyList<SigningJwk> GetPublishedPublicKeyJwks() => throw new NotSupportedException();
    }
}
