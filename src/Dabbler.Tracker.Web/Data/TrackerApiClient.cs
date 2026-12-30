using System.Globalization;
using System.Net;
using System.Text.Json;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Web.Data;

/// <summary>An Api call that failed, with a message to show the person.</summary>
public sealed class TrackerApiException(string message) : Exception(message);

/// <summary>
/// Calls the Api as the signed-in user. Every failure is a
/// <see cref="TrackerApiException"/>, whether the Api refused or could not be
/// reached.
/// </summary>
public sealed class TrackerApiClient(IHttpClientFactory httpClientFactory)
{
    public Task<T> GetAsync<T>(string url) => SendAsync<T>(HttpMethod.Get, url);

    /// <summary>A page of a list, and how many there are on every page together.</summary>
    public async Task<(List<T> Items, int Total)> GetPageAsync<T>(string url)
    {
        using var response = await SendCoreAsync(HttpMethod.Get, url, content: null);
        return (
            (await response.Content.ReadFromJsonAsync<List<T>>())!,
            int.Parse(response.Headers.GetValues(ApiHeaders.TotalCount).Single(), CultureInfo.InvariantCulture));
    }

    /// <summary>Sends a request whose answer carries a value.</summary>
    public async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendCoreAsync(method, url, ToJson(body));
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Sends a request whose answer is only that it was accepted.</summary>
    public async Task SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendCoreAsync(method, url, ToJson(body));
    }

    /// <summary>
    /// Adds a file to the item, the comment or the response whose attachments
    /// are at the address, without holding it whole in memory. It may take as
    /// long as it takes: the person can cancel it, which is a failure too.
    /// </summary>
    /// <param name="onProgress">Told, on any thread, how many bytes were sent so far.</param>
    public async Task<AttachmentDto> SendFileAsync(
        string url, string fileName, Stream content, Action<long>? onProgress, CancellationToken ct)
    {
        var form = new MultipartFormDataContent { { new StreamedFileContent(content, onProgress), "file", fileName } };
        using var response = await SendCoreAsync(
            new HttpRequestMessage(HttpMethod.Post, url) { Content = form },
            HttpCompletionOption.ResponseContentRead,
            ct,
            Timeout.InfiniteTimeSpan);
        return (await response.Content.ReadFromJsonAsync<AttachmentDto>())!;
    }

    /// <summary>
    /// The Api's answer with a file, or with the part of it that the Range
    /// header asks for, for the caller to read from and dispose of. The bytes
    /// are still on their way, so that a recording is never held in memory.
    /// </summary>
    public Task<HttpResponseMessage> GetFileAsync(string url, string? range, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrEmpty(range))
        {
            request.Headers.TryAddWithoutValidation("Range", range);
        }

        return SendCoreAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private static JsonContent? ToJson(object? body) =>
        body is null ? null : JsonContent.Create(body, body.GetType());

    private Task<HttpResponseMessage> SendCoreAsync(HttpMethod method, string url, HttpContent? content) =>
        SendCoreAsync(
            new HttpRequestMessage(method, url) { Content = content },
            HttpCompletionOption.ResponseContentRead,
            CancellationToken.None);

    private async Task<HttpResponseMessage> SendCoreAsync(
        HttpRequestMessage request, HttpCompletionOption completion, CancellationToken ct, TimeSpan? timeout = null)
    {
        var client = httpClientFactory.CreateClient("TrackerApi");
        client.Timeout = timeout ?? client.Timeout;
        HttpResponseMessage response;
        try
        {
            using (request)
            {
                response = await client.SendAsync(request, completion, ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new TrackerApiException("This was cancelled.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new TrackerApiException("The Api cannot be reached.");
        }

        // A range that the file does not have is for the browser to hear of.
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            return response;
        }

        using (response)
        {
            throw new TrackerApiException(await ReasonAsync(response));
        }
    }

    /// <summary>The field errors or the detail of the Api's ProblemDetails, where it gives either.</summary>
    private static async Task<string> ReasonAsync(HttpResponseMessage response)
    {
        if (response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            var problem = await response.Content.ReadFromJsonAsync<Problem>(JsonSerializerOptions.Web);
            if (problem?.Errors is { Count: > 0 } errors)
            {
                return string.Join(" ", errors.Values.SelectMany(messages => messages));
            }

            if (problem?.Detail is { } detail)
            {
                return detail;
            }
        }

        return response.StatusCode == HttpStatusCode.NotFound
            ? "This was not found, or you do not have access to it."
            : $"The Api refused the request ({(int)response.StatusCode}).";
    }

    private sealed record Problem(string? Detail, Dictionary<string, string[]>? Errors);
}
