using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.Forms;

/// <summary>What the answers to a form are for. Domain has the same purposes, by the same names.</summary>
[JsonConverter(typeof(FormPurposeJsonConverter))]
public enum FormPurpose
{
    Intake,
    Clarify,
    Verify
}

/// <summary>Writes a purpose as its name, and refuses a number, which might name no purpose.</summary>
public sealed class FormPurposeJsonConverter()
    : JsonStringEnumConverter<FormPurpose>(namingPolicy: null, allowIntegerValues: false);
