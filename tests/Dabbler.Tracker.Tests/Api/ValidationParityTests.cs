using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// The Api's half of the parity suite: Jint gives the recorded errors for each
/// case. Dabbler.Tracker.EndToEnd holds the renderer, in a browser, to the same
/// file.
/// </summary>
public sealed class ValidationParityTests
{
    private static readonly Dictionary<string, JsonElement> Cases = JsonDocument
        .Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "validation-parity-cases.json")))
        .RootElement.EnumerateArray()
        .ToDictionary(c => c.GetProperty("name").GetString()!);

    public static TheoryData<string> Names => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Jint_FindsTheRecordedErrors(string name)
    {
        var parityCase = Cases[name];

        var errors = new FormValidator().Validate(
            parityCase.GetProperty("form").GetRawText(), parityCase.GetProperty("answers"));

        Assert.Equal(
            JsonSerializer.Serialize(parityCase.GetProperty("errors")),
            JsonSerializer.Serialize(errors.Select(e => new object?[]
            {
                e.SectionId, e.TabId, e.RowIndex, e.FieldId, e.Kind, e.Message
            })));
    }
}
