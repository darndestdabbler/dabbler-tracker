using System.Text;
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
///   <item>Strings and property names are written as <c>JSON.stringify</c>
///         writes them: <c>\"</c>, <c>\\</c>, <c>\b</c>, <c>\t</c>, <c>\n</c>,
///         <c>\f</c>, <c>\r</c>, lowercase <c>\u00xx</c> for the other control
///         characters, and every other character as itself.</item>
///   <item>Numbers keep their original JSON text: <c>1.0</c> and <c>1</c>
///         give different bytes.</item>
/// </list>
/// </summary>
public static class CanonicalJson
{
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

        var output = new StringBuilder();
        Write(output, element);
        return Encoding.UTF8.GetBytes(output.ToString());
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

    private static void Write(StringBuilder output, JsonElement element)
    {
        var separator = "";
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                output.Append('{');
                foreach (var property in element.EnumerateObject()
                             .OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    output.Append(separator);
                    WriteString(output, property.Name);
                    output.Append(':');
                    Write(output, property.Value);
                    separator = ",";
                }
                output.Append('}');
                break;
            case JsonValueKind.Array:
                output.Append('[');
                foreach (var item in element.EnumerateArray())
                {
                    output.Append(separator);
                    Write(output, item);
                    separator = ",";
                }
                output.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(output, element.GetString()!);
                break;
            case JsonValueKind.Number:
                output.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                output.Append("true");
                break;
            case JsonValueKind.False:
                output.Append("false");
                break;
            case JsonValueKind.Null:
                output.Append("null");
                break;
            default:
                throw new InvalidOperationException(
                    $"CanonicalJson cannot serialize JsonValueKind.{element.ValueKind}.");
        }
    }

    // Utf8JsonWriter is not used because it escapes characters outside the
    // BMP whatever encoder it is given.
    private static void WriteString(StringBuilder output, string value)
    {
        output.Append('"');
        foreach (var c in value)
        {
            _ = c switch
            {
                '"' => output.Append("\\\""),
                '\\' => output.Append("\\\\"),
                '\b' => output.Append("\\b"),
                '\t' => output.Append("\\t"),
                '\n' => output.Append("\\n"),
                '\f' => output.Append("\\f"),
                '\r' => output.Append("\\r"),
                < ' ' => output.Append("\\u").Append(((int)c).ToString("x4")),
                _ => output.Append(c),
            };
        }
        output.Append('"');
    }
}
