using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Shared;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// The attachments that the steps of a form's walkthroughs name as
/// <c>attachment:&lt;id&gt;</c>, in the src of an image, a video or a poster. They
/// are files of the items of the form's project and of their comments. The files of a
/// response are not among them: they are for the person who answers and for
/// those who run the project, and they are deleted with an old draft.
/// </summary>
public sealed class WalkthroughMedia(TrackerDbContext db, AttachmentLinks links)
{
    private const string Prefix = "attachment:";

    /// <summary>
    /// The definition with the hash of each file it names, so that what is
    /// signed later says what the person was shown; or the reasons why it
    /// cannot be published. A definition that names none is returned as it is.
    /// </summary>
    public async Task<(JsonElement Definition, IReadOnlyList<string> Errors)> StampAsync(
        int projectId, JsonElement definition, CancellationToken ct)
    {
        if (definition.ValueKind != JsonValueKind.Object)
        {
            return (definition, []);
        }

        if (Parse(definition.GetRawText()) is not { } form)
        {
            return (definition, ["The definition has a property twice in one place, so answers to it could not be signed."]);
        }

        var media = Find(form).ToList();
        if (media.Count == 0)
        {
            return (definition, []);
        }

        var attachments = await FindAttachmentsAsync(projectId, media, ct);
        var errors = new List<string>();
        foreach (var file in media)
        {
            if (file.Id is not { } id || !attachments.TryGetValue(id, out var attachment))
            {
                errors.Add($"The {file.Place} names {file.Name}, which is not an attachment of this project.");
            }
            else if (!file.Accepts(attachment.ContentType))
            {
                errors.Add($"The {file.Place} names {file.Name}, which is {attachment.ContentType} and not {file.Expected}.");
            }
            else
            {
                file.Json["sha256"] = attachment.Sha256;
            }
        }

        return (JsonSerializer.SerializeToElement(form), errors);
    }

    /// <summary>
    /// The definition for the renderer, with a new link in place of each name.
    /// A link expires sooner than a form does, so this is done each time and
    /// never stored. A name of no file of this project, or of one that is there
    /// no longer, gets a link without a signature. That opens nothing, so the
    /// renderer says that the file could not be loaded.
    /// </summary>
    public async Task<string> LinkAsync(int projectId, string definitionJson, CancellationToken ct)
    {
        var form = Parse(definitionJson);
        var media = Find(form).ToList();
        if (media.Count == 0)
        {
            return definitionJson;
        }

        var attachments = await FindAttachmentsAsync(projectId, media, ct);
        var expiresAtUtc = DateTime.UtcNow + AttachmentLinks.ValidFor;
        foreach (var file in media)
        {
            if (file.Id is { } id)
            {
                file.Json["src"] = attachments.ContainsKey(id)
                    ? AddressFor(links.Create(id, expiresAtUtc))
                    : $"/{WebRoutes.AttachmentLinks}/{id}";
            }
        }

        return form!.ToJsonString();
    }

    /// <summary>Whether a published version of a form of the project names one of these attachments.</summary>
    public async Task<bool> IsPublishedAsync(int projectId, IReadOnlyCollection<int> attachmentIds, CancellationToken ct)
    {
        if (attachmentIds.Count == 0)
        {
            return false;
        }

        var definitions = db.FormVersions
            .Where(v => v.DefinitionJson.Contains(Prefix)
                && db.FormDefinitions.Any(f => f.Id == v.FormDefinitionId && f.ProjectId == projectId))
            .Select(v => v.DefinitionJson)
            .AsAsyncEnumerable();
        await foreach (var definition in definitions.WithCancellation(ct))
        {
            if (Find(Parse(definition)).Any(file => file.Id is { } id && attachmentIds.Contains(id)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The renderer loads https: addresses, and those relative to Web, which
    /// serves it. So where Web is at an http: address, as in development, the
    /// link is a relative one.
    /// </summary>
    private static string AddressFor(string link)
    {
        var url = new Uri(link);
        return url.Scheme == Uri.UriSchemeHttps ? link : url.PathAndQuery;
    }

    private async Task<Dictionary<int, Attachment>> FindAttachmentsAsync(
        int projectId, List<Medium> media, CancellationToken ct)
    {
        var ids = media.Select(file => file.Id).OfType<int>().ToList();
        return await db.Attachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && db.WorkItems.Any(i => i.ProjectId == projectId
                && (i.Id == a.WorkItemId || db.Comments.Any(c => c.Id == a.CommentId && c.WorkItemId == i.Id))))
            .ToDictionaryAsync(a => a.Id, ct);
    }

    /// <summary>Null when an object has a property twice, which a JsonNode cannot hold.</summary>
    private static JsonNode? Parse(string definitionJson)
    {
        try
        {
            return JsonNode.Parse(
                definitionJson, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The media that name an attachment, in every walkthrough, wherever it is in the form.</summary>
    private static IEnumerable<Medium> Find(JsonNode? node)
    {
        if (node is JsonObject field && TextOf(field, "fieldType") == "walkthrough")
        {
            return (field["steps"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(step =>
            {
                var place = $"step {TextOf(step, "stepId")} of the walkthrough {TextOf(field, "fieldId")}";
                var video = step["video"] as JsonObject;
                return new[]
                {
                    Medium.From(step["image"], $"image of the {place}", isRecording: false),
                    Medium.From(video, $"video of the {place}", isRecording: true),
                    Medium.From(video?["poster"], $"poster of the {place}", isRecording: false)
                }.OfType<Medium>();
            });
        }

        return node switch
        {
            JsonObject parent => parent.SelectMany(property => Find(property.Value)),
            JsonArray list => list.SelectMany(Find),
            _ => []
        };
    }

    private static string? TextOf(JsonObject json, string name) =>
        json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>One image, video or poster whose src, Name, names an attachment.</summary>
    private sealed record Medium(JsonObject Json, string Place, string Name, bool IsRecording)
    {
        /// <summary>Null when what follows the prefix is not an id.</summary>
        public int? Id => int.TryParse(
            Name[Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

        /// <summary>The player is told the type that the form declares, so a recording must be of that type.</summary>
        public string Expected => IsRecording ? $"the contentType of the step, {TextOf(Json, "contentType")}" : "an image";

        public static Medium? From(JsonNode? node, string place, bool isRecording) =>
            node is JsonObject json && TextOf(json, "src") is { } src && src.StartsWith(Prefix, StringComparison.Ordinal)
                ? new Medium(json, place, src, isRecording)
                : null;

        public bool Accepts(string contentType) => IsRecording
            ? contentType.StartsWith("video/") && contentType == TextOf(Json, "contentType")
            : contentType.StartsWith("image/");
    }
}
