using Dabbler.Tracker.Shared;

namespace Dabbler.Tracker.Web.Data;

/// <summary>Hands an item's file from the Api, which no browser can reach, to the signed-in user.</summary>
public static class AttachmentDownload
{
    public const string Route = "/projects/{projectId:int}/items/{number:int}/attachments/{id:int}";

    public static string Url(int projectId, int number, int id) =>
        $"/projects/{projectId}/items/{number}/attachments/{id}";

    public static async Task<IResult> GetAsync(
        int projectId, int number, int id, TrackerApiClient api, HttpContext http)
    {
        try
        {
            var file = await api.GetFileAsync($"{ApiRoutes.Projects}/{projectId}/items/{number}/attachments/{id}");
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
