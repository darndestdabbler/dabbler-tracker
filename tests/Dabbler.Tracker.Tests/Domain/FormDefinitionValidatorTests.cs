using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class FormDefinitionValidatorTests
{
    private static FormDefinitionValidator.Result Validate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return FormDefinitionValidator.Validate(doc.RootElement);
    }

    [Fact]
    public void Validate_ValidDefinition_ReturnsTitleDescriptionAndVersion()
    {
        var result = Validate("""
            {
              "formTitle": " Sample ",
              "formDescription": "A simple form",
              "formVersion": " 1.2 ",
              "sections": [{"name":"a"},{"name":"b"}]
            }
            """);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("Sample", result.Title);
        Assert.Equal("A simple form", result.Description);
        Assert.Equal("1.2", result.Version);
    }

    [Theory]
    [InlineData("""{"sections":[{"name":"a"}]}""")]
    [InlineData("""{"formTitle":"  ","sections":[{"name":"a"}]}""")]
    [InlineData("""{"formTitle":7,"sections":[{"name":"a"}]}""")]
    public void Validate_NoUsableTitle_IsRefused(string json)
    {
        var result = Validate(json);

        Assert.False(result.IsValid);
        Assert.Null(result.Title);
        Assert.Contains("formTitle", Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData("""{"formTitle":"Sample"}""")]
    [InlineData("""{"formTitle":"Sample","sections":[]}""")]
    [InlineData("""{"formTitle":"Sample","sections":{"name":"a"}}""")]
    public void Validate_NoSections_IsRefused(string json)
    {
        var result = Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains("sections", Assert.Single(result.Errors));
    }

    [Fact]
    public void Validate_SeveralProblems_ReportsThemAll()
    {
        Assert.Equal(2, Validate("{}").Errors.Count);
    }

    [Fact]
    public void Validate_RootThatIsNotAnObject_IsRefused()
    {
        var result = Validate("[1,2,3]");

        Assert.False(result.IsValid);
        Assert.Contains("JSON object", Assert.Single(result.Errors));
    }

    [Fact]
    public void Validate_NoVersion_IsValidWithANullVersion()
    {
        var result = Validate("""{"formTitle":"Sample","sections":[{"name":"a"}]}""");

        Assert.True(result.IsValid);
        Assert.Null(result.Version);
    }
}
