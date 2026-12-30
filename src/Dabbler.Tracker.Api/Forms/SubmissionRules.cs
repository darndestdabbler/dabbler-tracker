using System.Text.Json;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Drafting;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>What answers have to keep to be final: when they are submitted, and when they are corrected.</summary>
public sealed class SubmissionRules(TrackerDbContext db, FormValidator validator)
{
    /// <summary>
    /// What is wrong with the answers, each with where it is; empty when
    /// nothing is. Answers that are not an object have no fields to check, and
    /// are refused when they are signed. The response is that whose files the
    /// answers may name, or null while there is none.
    /// </summary>
    public async Task<List<(string Key, string Message)>> CheckAsync(
        FormAssignment assignment, FormVersion version, int? responseId, JsonElement data, CancellationToken ct)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var errors = validator.Validate(version.DefinitionJson, data)
            .Select(error => (KeyOf(error), $"{error.Label}: {error.Message}"))
            .ToList();
        return errors.Count > 0 || assignment.DeploymentId is null
            ? errors
            : await CheckScreenshotsAsync(assignment, version, responseId, data, ct);
    }

    /// <summary>
    /// Whether each screenshot that a testing form names is an image attached
    /// to the answers. The renderer's rules know nothing of attachments.
    /// </summary>
    private async Task<List<(string Key, string Message)>> CheckScreenshotsAsync(
        FormAssignment assignment, FormVersion version, int? responseId, JsonElement data, CancellationToken ct)
    {
        var images = await db.Attachments
            .Where(a => a.FormResponseId == responseId && responseId != null && a.ContentType.StartsWith("image/"))
            .Select(a => a.FileName)
            .ToListAsync(ct);
        var answers = AnswerReader.Read(version.DefinitionJson, data.GetRawText())
            .ToDictionary(a => a.FieldId, a => a.Answer);
        var revision = await db.WorkItemRevisions.SingleAsync(r => r.Id == assignment.BaseRevisionId, ct);
        var errors = new List<(string, string)>();
        foreach (var (index, criterion) in revision.AcceptanceCriteria.Index())
        {
            // A name that was typed before the result became Pass stays in the answers.
            var name = answers.GetValueOrDefault(TestingFormDrafter.ScreenshotFieldId(criterion.Id), "").Trim();
            if (answers.GetValueOrDefault(TestingFormDrafter.ResultFieldId(criterion.Id)) != TestingFormDrafter.Pass
                && !images.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add((
                    TestingFormDrafter.ScreenshotFieldId(criterion.Id),
                    $"Criterion {index + 1}, Screenshot: no image named \"{name}\" is attached."));
            }
        }

        return errors;
    }

    /// <summary>Where the error is, such as "about.name", or "references.1.email" in a second row.</summary>
    private static string KeyOf(FormFieldError error) => string.Join('.',
        new[] { error.SectionId, error.TabId, error.RowIndex?.ToString(), error.FieldId }.Where(part => part is not null));
}
