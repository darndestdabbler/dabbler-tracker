using Dabbler.Tracker.Shared;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// Hands a file from the Api, which no browser can reach, to the signed-in
/// user, or to whoever holds a signed link to it.
/// </summary>
public static class AttachmentDownload
{
    public const string Route = "/projects/{projectId:int}/items/{number:int}/attachments/{id:int}";

    public const string AssignmentRoute =
        "/projects/{projectId:int}/assignments/{assignmentId:int}/attachments/{id:int}";

    public const string LinkRoute = "/" + WebRoutes.AttachmentLinks + "/{id:int}";

    public static string Url(int projectId, int number, int id) =>
        $"/projects/{projectId}/items/{number}/attachments/{id}";

    public static string AssignmentUrl(int projectId, int assignmentId, int id) =>
        $"/projects/{projectId}/assignments/{assignmentId}/attachments/{id}";

    public static Task<IResult> GetAsync(
        int projectId, int number, int id, TrackerApiClient api, HttpContext http) =>
        HandOverAsync($"{ApiRoutes.Projects}/{projectId}/items/{number}/attachments/{id}", api, http);

    /// <summary>A file of someone's answers, for those who may read them.</summary>
    public static Task<IResult> GetFromAssignmentAsync(
        int projectId, int assignmentId, int id, TrackerApiClient api, HttpContext http) =>
        HandOverAsync($"{ApiRoutes.Projects}/{projectId}/assignments/{assignmentId}/attachments/{id}", api, http);

    /// <summary>The Api checks the signature, which is in the query.</summary>
    public static Task<IResult> GetFromLinkAsync(int id, TrackerApiClient api, HttpContext http) =>
        HandOverAsync($"{ApiRoutes.AttachmentLinks}/{id}{http.Request.QueryString}", api, http);

    private static async Task<IResult> HandOverAsync(string url, TrackerApiClient api, HttpContext http)
    {
        try
        {
            return new ApiFileResult(await api.GetFileAsync(url, http.Request.Headers.Range, http.RequestAborted));
        }
        catch (TrackerApiException ex)
        {
            return Results.Text(ex.Message, statusCode: StatusCodes.Status404NotFound);
        }
    }

    /// <summary>Passes the Api's answer on as it arrives, with what the browser needs to know of it.</summary>
    private sealed class ApiFileResult(HttpResponseMessage file) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            using (file)
            {
                http.Response.StatusCode = (int)file.StatusCode;
                var headers = http.Response.Headers;
                headers.ContentType = file.Content.Headers.ContentType?.ToString();
                headers.ContentLength = file.Content.Headers.ContentLength;
                headers.ContentDisposition = file.Content.Headers.ContentDisposition?.ToString();
                headers.ContentRange = file.Content.Headers.ContentRange?.ToString();
                headers.AcceptRanges = file.Headers.AcceptRanges.ToString();
                headers.XContentTypeOptions = "nosniff";
                await file.Content.CopyToAsync(http.Response.Body, http.RequestAborted);
            }
        }
    }

    /// <summary>A file's size for people to read, such as "12 KB" or "1.5 MB".</summary>
    public static string SizeLabel(long byteSize) =>
        byteSize >= 1024 * 1024
            ? FormattableString.Invariant($"{byteSize / (1024.0 * 1024):0.0} MB")
            : $"{(byteSize + 1023) / 1024} KB";
}
