using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// A criterion that did not pass for one person: it failed, or they ask for a
/// change. Screenshot is the name of an image attached to their answers.
/// </summary>
public sealed record TestFinding(
    AcceptanceCriterion Criterion, bool IsChangeRequest, int AssignmentId, int UserId, string Notes, string Screenshot);

public static class TestFindings
{
    /// <summary>What did not pass in a testing round about the revision, criterion by criterion.</summary>
    public static List<TestFinding> Read(IReadOnlyList<SubmittedAnswer> answers, WorkItemRevision revision)
    {
        var texts = answers.ToDictionary(a => a.Reference, a => a.Answered.Answer);
        var people = answers.Select(a => (a.Reference.AssignmentId, a.UserId)).Distinct().ToList();
        return (
            from criterion in revision.AcceptanceCriteria
            from person in people
            let result = TextOf(person.AssignmentId, TestingFormDrafter.ResultFieldId(criterion.Id))
            where result is TestingFormDrafter.Fail or TestingFormDrafter.ChangeRequest
            select new TestFinding(
                criterion,
                result == TestingFormDrafter.ChangeRequest,
                person.AssignmentId,
                person.UserId,
                TextOf(person.AssignmentId, TestingFormDrafter.NotesFieldId(criterion.Id)),
                TextOf(person.AssignmentId, TestingFormDrafter.ScreenshotFieldId(criterion.Id)))).ToList();

        string TextOf(int assignmentId, string fieldId) =>
            texts.GetValueOrDefault(new AnswerReference(assignmentId, fieldId), "").Trim();
    }
}
