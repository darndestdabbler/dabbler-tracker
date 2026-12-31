using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Drafting;

/// <summary>
/// Proposes a revision with the Claude API. The model only names the lines and
/// the criteria to change, and the answers behind each change: code applies
/// them, so what no answer asked for stays word for word.
/// </summary>
public sealed class ClaudeRevisionSynthesizer(HttpClient http, string? apiKey) : IRevisionSynthesizer
{
    private const string Instructions = """
        You help a software team keep the specification of a work item right. People answered questions about the item. You work out what their answers change in its specification and its acceptance criteria. A product manager reviews each change before it counts.

        Change only what an answer calls for, and leave everything else as it is. An answer that confirms what is already written changes nothing. Add an acceptance criterion where an answer settles something that can be checked. Write in the language and the style of the work item, in Markdown for the specification, and state what is wanted without mentioning the questions or the people.

        An answer with a step is about the step with that title in a series of images or recordings, such as mockups, that the people saw. You cannot see it: read the answer as being about that step only, and say in the note where the answer cannot be understood without it.

        specificationChanges, in the order of the lines and without overlap:
        - line: the number of the first line to replace. To insert without replacing, the number of the line to insert before, or one more than the last line to add at the end.
        - removedLines: how many lines are replaced, or 0 to insert.
        - newText: the lines that take their place, or an empty string to remove them only.
        - answers: the numbers of the answers behind the change, at least one.

        criterionChanges, at most one for each criterion:
        - criterion: the number of the criterion to reword or remove, or 0 for a new one.
        - newText: its new text, or an empty string to remove it.
        - answers: as above.

        note is one to three sentences for the product manager when answers contradict each other or the work item, or leave something important open; otherwise an empty string. Where answers contradict each other, change nothing about that point and say so in the note.

        When revisionThatWasAskedAbout is given, the item was edited after the questions were asked. The people answered about that older text. Apply what they meant to the current text, keep the edits made since, and say in the note where the two do not fit together.
        """;

    private static readonly Dictionary<string, JsonElement> AnswerSchema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["specificationChanges", "criterionChanges", "note"],
              "properties": {
                "specificationChanges": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["line", "removedLines", "newText", "answers"],
                    "properties": {
                      "line": { "type": "integer" },
                      "removedLines": { "type": "integer" },
                      "newText": { "type": "string" },
                      "answers": { "type": "array", "items": { "type": "integer" } }
                    }
                  }
                },
                "criterionChanges": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["criterion", "newText", "answers"],
                    "properties": {
                      "criterion": { "type": "integer" },
                      "newText": { "type": "string" },
                      "answers": { "type": "array", "items": { "type": "integer" } }
                    }
                  }
                },
                "note": { "type": "string" }
              }
            }
            """)!;

    public async Task<RevisionSynthesis> SynthesizeAsync(RevisionRequest request, CancellationToken ct)
    {
        var (changes, failure) = await ClaudeRequest.SendAsync<Changes>(
            http,
            apiKey,
            Instructions,
            "Read the work item and the answers, and write the changes.",
            "Reads the work item, with its lines, its criteria and the answers about it numbered from 1.",
            Describe(request),
            AnswerSchema,
            ct);
        if (changes is null)
        {
            return new RevisionSynthesis(null, failure);
        }

        var revision = request.Item.CurrentRevision;
        return ReasonToRefuse(changes, revision, request.Answers.Count) is { } reason
            ? new RevisionSynthesis(null, $"Claude's proposal cannot be used. {reason} Try again.")
            : new RevisionSynthesis(
                new RevisionProposal(
                    revision.RevisionNumber,
                    string.IsNullOrWhiteSpace(changes.Note) ? null : changes.Note,
                    ChangeSpecification(LinesOf(revision), changes.SpecificationChanges, request.Answers),
                    ChangeCriteria(revision.AcceptanceCriteria, changes.CriterionChanges, request.Answers)),
                null);
    }

    private static List<Block> Describe(RevisionRequest request)
    {
        var current = request.Item.CurrentRevision;
        var people = request.Answers.Select(a => a.Reference.AssignmentId).Distinct().ToList();
        var data = JsonSerializer.Serialize(
            new
            {
                request.Item.Type,
                request.Item.Title,
                current.Summary,
                SpecificationLines = LinesOf(current).Select((text, index) => new { Line = index + 1, Text = text }),
                AcceptanceCriteria = current.AcceptanceCriteria.Select(
                    (criterion, index) => new { Criterion = index + 1, criterion.Text }),
                RevisionThatWasAskedAbout = request.BaseRevision.RevisionNumber == current.RevisionNumber
                    ? null
                    : new
                    {
                        request.BaseRevision.Summary,
                        Specification = request.BaseRevision.SpecificationMarkdown,
                        AcceptanceCriteria = request.BaseRevision.AcceptanceCriteria.Select(c => c.Text)
                    },
                WhyTheyWereAsked = request.Reason,
                Answers = request.Answers.Select((answer, index) => new
                {
                    Number = index + 1,
                    Person = people.IndexOf(answer.Reference.AssignmentId) + 1,
                    answer.Roles,
                    answer.Step,
                    answer.Question,
                    answer.Answer
                })
            },
            ClaudeRequest.Json);
        return [new BetaTextBlockParam { Text = data }];
    }

    private static string? ReasonToRefuse(Changes changes, WorkItemRevision revision, int answerCount)
    {
        var answers = changes.SpecificationChanges.Select(c => c.Answers)
            .Concat(changes.CriterionChanges.Select(c => c.Answers));
        if (answers.Any(numbers => numbers.Count == 0 || numbers.Any(n => n < 1 || n > answerCount)))
        {
            return "A change does not name the answer behind it.";
        }

        var lineCount = LinesOf(revision).Length;
        var next = 1;
        foreach (var change in changes.SpecificationChanges)
        {
            // Compared without adding, which could overflow.
            if (change.Line < next || change.Line > lineCount + 1
                || change.RemovedLines < 0 || change.RemovedLines > lineCount + 1 - change.Line
                || (change.RemovedLines == 0 && change.NewText == ""))
            {
                return "A change does not fit the lines of the specification.";
            }

            next = change.Line + change.RemovedLines;
        }

        var changed = changes.CriterionChanges.Where(c => c.Criterion != 0).Select(c => c.Criterion).ToList();
        return changed.Any(n => n < 1 || n > revision.AcceptanceCriteria.Count)
            || changed.Distinct().Count() < changed.Count
            || changes.CriterionChanges.Any(c => c.Criterion == 0 && string.IsNullOrWhiteSpace(c.NewText))
                ? "A change does not fit the acceptance criteria."
                : null;
    }

    private static List<ProposedPart> ChangeSpecification(
        string[] lines, IReadOnlyList<SpecificationChange> changes, IReadOnlyList<RoundAnswer> answers)
    {
        var parts = new List<ProposedPart>();
        var next = 0;
        foreach (var change in changes)
        {
            Keep(change.Line - 1);
            parts.Add(new ProposedPart(
                change.RemovedLines == 0 ? null : Join(next, next + change.RemovedLines),
                change.NewText == "" ? null : change.NewText.ReplaceLineEndings("\n"),
                Behind(change.Answers, answers)));
            next += change.RemovedLines;
        }

        Keep(lines.Length);
        return parts;

        void Keep(int end)
        {
            if (end > next)
            {
                parts.Add(new ProposedPart(Join(next, end), Join(next, end), []));
                next = end;
            }
        }

        string Join(int start, int end) => string.Join('\n', lines[start..end]);
    }

    private static List<ProposedPart> ChangeCriteria(
        IReadOnlyList<AcceptanceCriterion> criteria,
        IReadOnlyList<CriterionChange> changes,
        IReadOnlyList<RoundAnswer> answers) =>
        criteria.Select((criterion, index) =>
                changes.SingleOrDefault(c => c.Criterion == index + 1) is { } change
                    ? new ProposedPart(
                        criterion.Text,
                        string.IsNullOrWhiteSpace(change.NewText) ? null : change.NewText,
                        Behind(change.Answers, answers),
                        criterion.Id)
                    : new ProposedPart(criterion.Text, criterion.Text, [], criterion.Id))
            .Concat(changes.Where(c => c.Criterion == 0)
                .Select(c => new ProposedPart(null, c.NewText, Behind(c.Answers, answers))))
            .ToList();

    private static List<AnswerReference> Behind(IReadOnlyList<int> numbers, IReadOnlyList<RoundAnswer> answers) =>
        numbers.Distinct().Select(number => answers[number - 1].Reference).ToList();

    /// <summary>The specification's lines; none when nothing is written yet.</summary>
    private static string[] LinesOf(WorkItemRevision revision) => revision.SpecificationMarkdown == ""
        ? []
        : revision.SpecificationMarkdown.ReplaceLineEndings("\n").Split('\n');

    private sealed record Changes(
        IReadOnlyList<SpecificationChange> SpecificationChanges,
        IReadOnlyList<CriterionChange> CriterionChanges,
        string Note);

    private sealed record SpecificationChange(
        int Line, int RemovedLines, string NewText, IReadOnlyList<int> Answers);

    private sealed record CriterionChange(int Criterion, string NewText, IReadOnlyList<int> Answers);
}
