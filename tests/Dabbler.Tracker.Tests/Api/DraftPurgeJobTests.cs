using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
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
