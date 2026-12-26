using System.Text;
using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using Dabbler.Tracker.Domain.Forms;

namespace Dabbler.Tracker.Drafting;

/// <summary>
/// Drafts with the Claude API. The model only writes questions: code makes the
/// form from them, so no guess can be left without its review flag.
/// </summary>
public sealed class ClaudeFormDrafter(HttpClient http, string? apiKey) : IFormDrafter
{
    /// <summary>With this many images of this size, a request stays within what the API takes.</summary>
    public const int MaxImages = 10;

    /// <summary>10 MB, the API's limit for an image, once it is in base64.</summary>
    public const int MaxImageBytes = 10_000_000 / 4 * 3;

    public const int MaxFormBytes = 100_000;

    private const string Instructions = """
        You help a software team find out what a work item should be before it is built. You write the questions of one short form, which the people named by their project roles fill in. A product manager reviews it first.

        Write 3 to 7 questions about what the specification and the acceptance criteria leave open, contradict or assume, the most important first. Ask nothing that they, or the answers of earlier rounds, already settle. Ask one thing per question, in plain words that people in the given roles can answer, and in the language of the work item.

        For each question:
        - text: the question itself.
        - help: one sentence on why it matters or what to consider, or an empty string.
        - options: the possible answers when there are few and they are clear; otherwise an empty array, for an answer in the person's own words.
        - severalOptions: whether more than one option can be chosen.
        - guess: your best guess at the answer, for the person to confirm or correct. With options, it is the exact text of those you expect; otherwise it is one text. Leave the array empty when the work item gives you no basis for a guess.
        - required: whether the work cannot start without an answer.
        - aboutStep: the number of the one step in walkthroughSteps that the question is about, or 0 when it is about none. The people see these steps, as images or recordings, in the form. You are given only their titles and captions, so ask what a step leaves open and do not describe what it looks like.

        introduction is one or two sentences that tell the people what the form is about.
        """;

    private static readonly Dictionary<string, JsonElement> AnswerSchema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["introduction", "questions"],
              "properties": {
                "introduction": { "type": "string" },
                "questions": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["text", "help", "options", "severalOptions", "guess", "required", "aboutStep"],
                    "properties": {
                      "text": { "type": "string" },
                      "help": { "type": "string" },
                      "options": { "type": "array", "items": { "type": "string" } },
                      "severalOptions": { "type": "boolean" },
                      "guess": { "type": "array", "items": { "type": "string" } },
                      "required": { "type": "boolean" },
                      "aboutStep": { "type": "integer" }
                    }
                  }
                }
              }
            }
            """)!;

    public async Task<FormDraft> DraftAsync(FormDraftRequest request, CancellationToken ct)
    {
        var (answer, failure) = await ClaudeRequest.SendAsync<Answer>(
            http,
            apiKey,
            Instructions,
            "Read the work item and write the form's questions.",
            "Reads the work item, the earlier rounds of questions about it with their answers, the steps of the walkthrough in the form, and the attached files.",
            Describe(request),
            AnswerSchema,
            ct);
        if (answer is null)
        {
            return new FormDraft(null, failure);
        }

        var form = CreateForm(request, answer);
        var errors = FormDefinitionValidator.ValidateClarifyDraft(form);
        return errors.Count == 0
            ? new FormDraft(form, null)
            : new FormDraft(null, $"Claude's draft cannot be used. {string.Join(" ", errors)}");
    }

    /// <summary>The untrusted data: one JSON text, and the images it numbers.</summary>
    private static List<Block> Describe(FormDraftRequest request)
    {
        var images = new List<Block>();
        var files = request.Files.Select(file =>
        {
            if (file.ContentType == "application/json")
            {
                return file.Content.Length <= MaxFormBytes
                    ? new { file.FileName, Content = Encoding.UTF8.GetString(file.Content) }
                    : new { file.FileName, Content = "(left out: too large)" };
            }

            if (images.Count == MaxImages || file.Content.Length > MaxImageBytes)
            {
                return new { file.FileName, Content = "(left out: too large, or too many images)" };
            }

            images.Add(new BetaImageBlockParam
            {
                Source = new BetaBase64ImageSource
                {
                    Data = Convert.ToBase64String(file.Content),
                    MediaType = file.ContentType
                }
            });
            return new { file.FileName, Content = $"(image {images.Count} below)" };
        }).ToList();

        var data = JsonSerializer.Serialize(
            new
            {
                request.Item.Type,
                request.Item.Title,
                request.BaseRevision.Summary,
                Specification = request.BaseRevision.SpecificationMarkdown,
                AcceptanceCriteria = request.BaseRevision.AcceptanceCriteria.Select(c => c.Text),
                WhyThisRound = request.Reason,
                RolesOfThePeopleToAsk = request.RecipientRoles,
                request.EarlierRounds,
                WalkthroughSteps = StepsOf(request).Select((step, index) => new
                {
                    Step = index + 1,
                    Title = Text(step.Step, "title"),
                    Caption = Text(step.Step, "caption")
                }),
                Files = files
            },
            ClaudeRequest.Json);
        return [new BetaTextBlockParam { Text = data }, .. images];
    }

    /// <summary>The steps of all the walkthroughs, in the order in which the model has them numbered.</summary>
    private static List<(string? FieldId, JsonElement Step)> StepsOf(FormDraftRequest request) =>
        request.Walkthroughs.SelectMany(
            walkthrough => walkthrough.GetProperty("steps").EnumerateArray(),
            (walkthrough, step) => (Text(walkthrough, "fieldId"), step)).ToList();

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement CreateForm(FormDraftRequest request, Answer answer)
    {
        var steps = StepsOf(request);
        return JsonSerializer.SerializeToElement(
            new
            {
                FormTitle = $"{request.Item.Key}: {request.Item.Title}",
                FormDescription = answer.Introduction,
                Sections = new[]
                {
                    new
                    {
                        SectionId = "questions",
                        SectionTitle = "Questions",
                        SectionType = "standard",
                        Fields = request.Walkthroughs.Cast<object>()
                            .Concat(answer.Questions.Select((question, index) => CreateField(question, index, steps)))
                    }
                }
            },
            ClaudeRequest.Json);
    }

    private static object CreateField(
        Question question, int index, IReadOnlyList<(string? FieldId, JsonElement Step)> steps)
    {
        var options = question.Options.Where(o => !string.IsNullOrWhiteSpace(o)).Distinct().ToList();
        var guesses = question.Guess
            .Where(g => options.Count == 0 ? !string.IsNullOrWhiteSpace(g) : options.Contains(g))
            .Distinct()
            .ToList();
        var several = options.Count > 0 && question.SeveralOptions;
        return new
        {
            FieldId = $"question-{index + 1}",
            FieldLabel = question.Text,
            FieldType = options.Count == 0 ? "textarea" : several ? "checkbox-group" : "radio",
            HelpText = question.Help == "" ? null : question.Help,
            question.Required,
            Options = options.Count == 0 ? null : options.Select(o => new { Value = o, Label = o }),
            Value = guesses.Count == 0 ? null : several ? guesses : (object)guesses[0],
            RequiresHumanReview = guesses.Count == 0 ? (bool?)null : true,
            // A number that is no step's leaves the question about none.
            AboutStep = question.AboutStep >= 1 && question.AboutStep <= steps.Count
                ? new
                {
                    steps[question.AboutStep - 1].FieldId,
                    StepId = Text(steps[question.AboutStep - 1].Step, "stepId")
                }
                : null
        };
    }

    private sealed record Answer(string Introduction, IReadOnlyList<Question> Questions);

    private sealed record Question(
        string Text,
        string Help,
        IReadOnlyList<string> Options,
        bool SeveralOptions,
        IReadOnlyList<string> Guess,
        bool Required,
        int AboutStep);
}
