using System.Text.Json;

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

    /// <summary>Sends a request whose answer carries a value.</summary>
    public async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendCoreAsync(method, url, body);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Sends a request whose answer is only that it was accepted.</summary>
    public async Task SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendCoreAsync(method, url, body);
    }

    private async Task<HttpResponseMessage> SendCoreAsync(HttpMethod method, string url, object? body)
    {
        using var request = new HttpRequestMessage(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType())
        };

        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient("TrackerApi").SendAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new TrackerApiException("The Api cannot be reached.");
        }

        if (response.IsSuccessStatusCode)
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

        return response.StatusCode == System.Net.HttpStatusCode.NotFound
            ? "This was not found, or you do not have access to it."
            : $"The Api refused the request ({(int)response.StatusCode}).";
    }

    private sealed record Problem(string? Detail, Dictionary<string, string[]>? Errors);
}
