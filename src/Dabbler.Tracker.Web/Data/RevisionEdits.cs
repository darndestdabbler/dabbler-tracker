using Dabbler.Tracker.Shared.WorkItems;

namespace Dabbler.Tracker.Web.Data;

/// <summary>A specification and acceptance criteria while a person edits them.</summary>
public sealed class RevisionEdits
{
    public string Specification { get; set; } = "";

    public List<Criterion> Criteria { get; init; } = [];

    /// <summary>What the revision says, to edit.</summary>
    public static RevisionEdits Of(WorkItemRevisionDto revision) => new()
    {
        Specification = revision.SpecificationMarkdown,
        Criteria = revision.AcceptanceCriteria.Select(c => new Criterion { Id = c.Id, Text = c.Text }).ToList()
    };

    public List<AcceptanceCriterionInput> CriteriaToSave() =>
        Criteria.Select(c => new AcceptanceCriterionInput(c.Id, c.Text)).ToList();

    /// <summary>Id is that of a criterion the item already has, and null for a new one.</summary>
    public sealed class Criterion
    {
        public Guid? Id { get; init; }

        public string Text { get; set; } = "";
    }
}
