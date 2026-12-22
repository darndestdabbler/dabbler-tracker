using System.Text.Encodings.Web;
using System.Text.Json;

namespace Dabbler.Tracker.Domain.Signing;

/// <summary>
/// Deterministic UTF-8 JSON serialization: the bytes a submission's
/// signature is made over. A verifier must rebuild exactly these bytes.
///
/// Rules:
/// <list type="bullet">
///   <item>Object keys are sorted by UTF-16 code unit (ordinal), as
///         JavaScript compares strings.</item>
///   <item>Arrays preserve input order.</item>
///   <item>No whitespace between tokens.</item>
///   <item>Strings use <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/>,
///         which leaves HTML characters and most non-ASCII text as they are.
///         It is not the same as <c>JSON.stringify</c>: characters outside the
///         BMP, such as emoji, are written as an escaped surrogate pair in
///         uppercase hex, and a JavaScript verifier has to do the same.</item>
///   <item>Numbers keep their original JSON text: <c>1.0</c> and <c>1</c>
///         give different bytes.</item>
/// </list>
/// </summary>
public static class CanonicalJson
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        SkipValidation = false,
    };

    public static byte[] Canonicalize(JsonElement element)
    {
        // Duplicate-key check before serialization: System.Text.Json
        // tolerates duplicate property names on parse (preserving order),
        // but the canonical bytes we sign would emit both — and a browser
        // verifier using `JSON.parse` collapses to one. The two views of
        // the same payload then disagree, which would manifest as a
        // signature mismatch on otherwise-valid data. Refuse it up front
        // so the caller can report it with a clear message.
        EnsureNoDuplicateKeys(element, path: "$");

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            Write(writer, element);
        }
        return stream.ToArray();
    }

    public static byte[] Canonicalize(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Canonicalize(doc.RootElement);
    }

    /// <summary>
    /// Thrown by <see cref="Canonicalize(JsonElement)"/> when an object
    /// in the payload has two or more properties with the same name. Such
    /// payloads cannot be deterministically reproduced by a JSON.parse-
    /// based offline verifier.
    /// </summary>
    public sealed class DuplicateKeyException : InvalidOperationException
    {
        public DuplicateKeyException(string path, string duplicateName)
            : base($"Duplicate JSON property name '{duplicateName}' at '{path}'.")
        {
            Path = path;
            DuplicateName = duplicateName;
        }

        public string Path { get; }
        public string DuplicateName { get; }
    }

    private static void EnsureNoDuplicateKeys(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name))
                    {
                        throw new DuplicateKeyException(path, property.Name);
                    }
                    EnsureNoDuplicateKeys(property.Value, $"{path}.{property.Name}");
                }
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    EnsureNoDuplicateKeys(item, $"{path}[{index}]");
                    index++;
                }
                break;
        }
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject()
                             .OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: false);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;
            default:
                throw new InvalidOperationException(
                    $"CanonicalJson cannot serialize JsonValueKind.{element.ValueKind}.");
        }
    }
}
