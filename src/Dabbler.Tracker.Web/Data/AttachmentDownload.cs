using Dabbler.Tracker.Shared;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// Hands a file from the Api, which no browser can reach, to the signed-in
/// user, or to whoever holds a signed link to it.
/// </summary>
public static class AttachmentDownload
{
    public const string Route = "/projects/{projectId:int}/items/{number:int}/attachments/{id:int}";

    public const string LinkRoute = "/" + WebRoutes.AttachmentLinks + "/{id:int}";

    public static string Url(int projectId, int number, int id) =>
        $"/projects/{projectId}/items/{number}/attachments/{id}";

    public static Task<IResult> GetAsync(
        int projectId, int number, int id, TrackerApiClient api, HttpContext http) =>
        HandOverAsync($"{ApiRoutes.Projects}/{projectId}/items/{number}/attachments/{id}", api, http);

    /// <summary>The Api checks the signature, which is in the query.</summary>
    public static Task<IResult> GetFromLinkAsync(int id, TrackerApiClient api, HttpContext http) =>
        HandOverAsync($"{ApiRoutes.AttachmentLinks}/{id}{http.Request.QueryString}", api, http);

    private static async Task<IResult> HandOverAsync(string url, TrackerApiClient api, HttpContext http)
    {
        try
        {
            var file = await api.GetFileAsync(url);
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.Content, file.ContentType, file.FileName);
        }
        catch (TrackerApiException ex)
        {
            return Results.Text(ex.Message, statusCode: StatusCodes.Status404NotFound);
        }
    }

    /// <summary>A file's size for people to read, such as "12 KB" or "1.5 MB".</summary>
    public static string SizeLabel(long byteSize) =>
        byteSize >= 1024 * 1024
            ? FormattableString.Invariant($"{byteSize / (1024.0 * 1024):0.0} MB")
            : $"{(byteSize + 1023) / 1024} KB";
}
