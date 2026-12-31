using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// What Web's form-link page calls before anyone is signed in. Program.cs
/// lets these through with the internal key alone.
/// </summary>
[ApiController]
[Route(ApiRoutes.FormLinks)]
public class FormLinksController(FormLinkService links) : ControllerBase
{
    /// <summary>
    /// Says whom and what a link is for. Web must still check the 6-digit
    /// code mailed to that address before it opens the assignment.
    /// </summary>
    [HttpPost("redeem")]
    public async Task<ActionResult<RedeemedFormLinkDto>> Redeem(RedeemFormLinkRequest request, CancellationToken ct)
    {
        var (outcome, link) = await links.RedeemAsync(request.Token, ct);
        return outcome == FormLinkOutcome.Done ? link! : Refusal(outcome);
    }

    /// <summary>Mails the person their own link, if they were asked to fill in the same form.</summary>
    [HttpPost("request-own")]
    public async Task<ActionResult> RequestOwn(RequestOwnFormLinkRequest request, CancellationToken ct)
    {
        var outcome = await links.RequestOwnAsync(request.Token, request.Email, ct);
        return outcome == FormLinkOutcome.Done ? NoContent() : Refusal(outcome);
    }

    private ObjectResult Refusal(FormLinkOutcome outcome) => outcome switch
    {
        FormLinkOutcome.TooMany => Problem(
            "This link was used too often. Try again in 15 minutes.",
            statusCode: StatusCodes.Status429TooManyRequests),
        FormLinkOutcome.Archived => Problem(
            "This form's project is archived, so no new link was sent.",
            statusCode: StatusCodes.Status409Conflict),
        _ => Problem("This form link is not valid, or has expired.", statusCode: StatusCodes.Status404NotFound)
    };
}
