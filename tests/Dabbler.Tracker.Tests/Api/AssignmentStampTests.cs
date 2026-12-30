using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class AssignmentStampTests
{
    private const string Block =
        """{"projectId":1,"assignmentId":2,"formId":3,"formVersion":4,"issuedTo":"ada@example.test"}""";

    private static readonly AssignmentStamp Stamp = new(1, 2, 3, 4, "ada@example.test");

    [Fact]
    public void ApplyTo_AddsTheBlock_AndCopiesTheRestAsWritten() =>
        Assert.Equal(
            $$"""{"formTitle":"Caf\u00e9 é","formVersion":"1.0","sections":[ {"n": 1.0} ],"assignment":{{Block}}}""",
            Stamp.ApplyTo("""{ "formTitle": "Caf\u00e9 é", "formVersion": "1.0", "sections": [ {"n": 1.0} ] }"""));

    [Fact]
    public void ApplyTo_ReplacesABlockTheDefinitionCameWith()
    {
        var stamped = Stamp.ApplyTo("""{"assignment":{"projectId":99,"issuedTo":"someone else"},"sections":[]}""");

        Assert.Equal($$"""{"sections":[],"assignment":{{Block}}}""", stamped);
    }

    [Fact]
    public void ApplyTo_AnAddressWithAnyCharacter_StaysReadable()
    {
        const string address = "o'brien+\"é\"@example.test";

        using var stamped = JsonDocument.Parse((Stamp with { IssuedTo = address }).ApplyTo("{}"));

        Assert.Equal(address, stamped.RootElement.GetProperty("assignment").GetProperty("issuedTo").GetString());
    }
}
