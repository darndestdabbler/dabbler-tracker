using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class FormVersionTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    private static FormVersion? Publish(string json, out IReadOnlyList<string> errors)
    {
        using var doc = JsonDocument.Parse(json);
        var form = new FormDefinition { Id = 7, OrganizationId = 1, ProjectId = 3, Name = "Feedback" };
        return FormVersion.Publish(form, 2, FormPurpose.Verify, doc.RootElement, 10, Now, out errors);
    }

    [Fact]
    public void Publish_ValidDefinition_ReturnsTheVersion_UnderTheFormsOrganization()
    {
        const string json = """{ "formTitle": "Feedback",  "sections": [{ "name": "a" }] }""";

        var version = Publish(json, out var errors);

        Assert.Empty(errors);
        Assert.NotNull(version);
        Assert.Equal(1, version.OrganizationId);
        Assert.Equal(7, version.FormDefinitionId);
        Assert.Equal(2, version.VersionNumber);
        Assert.Equal(FormPurpose.Verify, version.Purpose);
        Assert.Equal(json, version.DefinitionJson);
        Assert.Equal(10, version.PublishedByUserId);
        Assert.Equal(Now, version.PublishedAtUtc);
    }

    [Fact]
    public void Publish_InvalidDefinition_ReturnsNoVersion_AndEveryReason()
    {
        var version = Publish("{}", out var errors);

        Assert.Null(version);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void APublishedVersion_HasNothingThatChangesIt()
    {
        Assert.Empty(typeof(FormVersion).GetConstructors());
        Assert.All(typeof(FormVersion).GetProperties(), property => Assert.Null(property.GetSetMethod()));
    }
}
