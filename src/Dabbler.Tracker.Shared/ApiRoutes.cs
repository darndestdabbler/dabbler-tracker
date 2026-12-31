namespace Dabbler.Tracker.Shared;

/// <summary>Where the Api's actions are, relative to its base URL.</summary>
public static class ApiRoutes
{
    /// <summary>
    /// A project's own actions are at /{projectId}, its members at
    /// /{projectId}/members, its API tokens at /{projectId}/api-tokens, its
    /// forms at /{projectId}/forms, its deployments at
    /// /{projectId}/deployments, everyone's assignments, for a PM or a
    /// SystemAdmin, at /{projectId}/assignments, each with its answers at
    /// /{assignmentId}, with /corrections and /cancel and the files at
    /// /attachments/{id} below it, the inferred requirements that a PM or BA
    /// verifies at /{projectId}/items/baseline, and its work items at
    /// /{projectId}/items/{number}, each with its files at /attachments/{id},
    /// its comments at /comments/{id}, its links at
    /// /links/{id}, its refinement rounds at /rounds, each with its draft
    /// form at /{roundNumber}/draft, which /draft/preview makes ready to be
    /// shown, and sent at /{roundNumber}/send, with the
    /// revision proposed from the answers at /{roundNumber}/proposal and decided
    /// at /{roundNumber}/approve and /no-change-needed, its spec pack at
    /// /spec-pack and to read at /spec-pack/markdown, the dabbler runs that
    /// developed it at /development-runs, the analyst's checks of what they
    /// showed at /analyst-checks, each closed at /{roundNumber}/close, its
    /// rounds of testing at /testing-rounds, and its events and comments together at /timeline below
    /// it.
    /// </summary>
    public const string Projects = "api/projects";

    /// <summary>
    /// One assignment, for the person it asks, is at /{assignmentId}; they
    /// answer it at /{assignmentId}/response/save-draft and /submit, and add
    /// files to their draft at /{assignmentId}/response/attachments.
    /// </summary>
    public const string FormAssignments = "api/form-assignments";

    /// <summary>The items, questions and forms that are the caller's own, in all their projects.</summary>
    public const string MyWork = "api/my-work";

    /// <summary>/redeem and /request-own, which need no signed-in user.</summary>
    public const string FormLinks = "api/form-links";

    /// <summary>
    /// The file of a signed link is at /{attachmentId}, with the link's query.
    /// It needs no signed-in user.
    /// </summary>
    public const string AttachmentLinks = "api/attachment-links";

    /// <summary>How large a file may be, which needs no signed-in user.</summary>
    public const string AttachmentLimits = "api/attachment-limits";

    /// <summary>
    /// For dabbler and other programs, which send a project's API token. The
    /// project the token is for is at /project. Its items are at
    /// /items/{number}, each with its spec pack at /spec-pack, with /runs to post
    /// the results of a run to, /runs/evidence to post what shows them, and with /clarification-requests to raise a
    /// question that the pack does not settle. The requirements inferred from an
    /// application that already exists are posted to /baseline.
    /// </summary>
    public const string Dabbler = "api/dabbler";

    /// <summary>One user is at /{userId}, and what identifies them is deleted at /{userId}/personal-data.</summary>
    public const string Users = "api/users";
}

/// <summary>Web's addresses that the Api makes links to, relative to Web's base URL.</summary>
public static class WebRoutes
{
    /// <summary>The file of a signed link is at /{attachmentId}.</summary>
    public const string AttachmentLinks = "attachment-links";
}

/// <summary>Headers of Tracker's own, beside Dabbler.Security's.</summary>
public static class ApiHeaders
{
    /// <summary>
    /// Sent for a session that a form link opened: the one assignment the
    /// Api lets it reach.
    /// </summary>
    public const string FormAssignmentId = "X-Form-Assignment-Id";

    /// <summary>
    /// Answered with a project's work items: how many match the query, on
    /// every page together.
    /// </summary>
    public const string TotalCount = "X-Total-Count";
}
