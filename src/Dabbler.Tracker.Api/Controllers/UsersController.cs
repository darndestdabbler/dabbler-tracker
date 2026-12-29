using Dabbler.Security.Authorization;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Users;
using Dabbler.Tracker.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Dabbler.Tracker.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Users)]
public class UsersController(PiiDeletionService pii) : ControllerBase
{
    /// <summary>
    /// Deletes what identifies a person, for good. The person does this
    /// themselves, or a SystemAdmin does it for them.
    /// </summary>
    [HttpDelete("{userId:int}/personal-data")]
    public async Task<ActionResult> DeletePersonalData(int userId, CancellationToken ct)
    {
        if (User.UserId() != userId && !User.IsInRole(BakedInRoles.SystemAdmin))
        {
            return Problem(
                "Only a SystemAdmin can delete someone else's personal data.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await pii.DeleteAsync(userId, User.UserId(), ct) ? NoContent() : NotFound();
    }
}
