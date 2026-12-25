using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// The <c>assignment</c> block of a <c>.form.json</c>: what a copy was issued
/// for, so that a downloaded or offline copy still says where it came from.
/// Anyone holding the file can edit it, so nothing in the Api reads it back.
/// </summary>
public sealed record AssignmentStamp(int ProjectId, int AssignmentId, int FormId, int FormVersion, string IssuedTo)
{
    private const string Name = "assignment";

    /// <summary>
    /// The definition with this block in place of any it had. Everything else
    /// is copied as it was written.
    /// </summary>
    public string ApplyTo(string definitionJson)
    {
        using var definition = JsonDocument.Parse(definitionJson);
        var stamped = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(stamped))
        {
            writer.WriteStartObject();
            foreach (var property in definition.RootElement.EnumerateObject().Where(p => !p.NameEquals(Name)))
            {
                writer.WritePropertyName(property.Name);
                writer.WriteRawValue(property.Value.GetRawText());
            }

            writer.WritePropertyName(Name);
            JsonSerializer.Serialize(writer, this, JsonSerializerOptions.Web);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stamped.WrittenSpan);
    }
}
