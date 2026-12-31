using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// Stands in for the Api behind Web's "TrackerApi" client: answers each
/// request as set up, and keeps what was sent. A request that was not set up
/// is answered with 404.
/// </summary>
public sealed class FakeTrackerApi : HttpMessageHandler, IHttpClientFactory
{
    /// <summary>What it answers when a page with a FilePicker asks how large a file may be.</summary>
    public static readonly AttachmentLimitsDto Limits = new(10 * 1024 * 1024, 200 * 1024 * 1024);

    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = new()
    {
        ["GET " + ApiRoutes.AttachmentLimits] = () => new() { Content = JsonContent.Create(Limits) }
    };

    /// <summary>Every request so far, as "METHOD path?query body".</summary>
    public List<string> Requests { get; } = [];

    /// <summary>Makes every request fail, as when the Api is down.</summary>
    public bool IsDown { get; set; }

    /// <summary>Answers a request, such as "GET api/projects", whatever its query, from now on.</summary>
    public void Answer(string request, object? body = null, HttpStatusCode status = HttpStatusCode.OK) =>
        _answers[request] = () => new HttpResponseMessage(status)
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType())
        };

    /// <summary>Answers a request with a page of a list, of which there are more on other pages.</summary>
    public void AnswerPage<T>(string request, List<T> items, int total) =>
        _answers[request] = () => new HttpResponseMessage
        {
            Content = JsonContent.Create(items),
            Headers = { { ApiHeaders.TotalCount, total.ToString(CultureInfo.InvariantCulture) } }
        };

    /// <summary>The Range header of the last request.</summary>
    public string? LastRange { get; private set; }

    /// <summary>Answers a request with a file to download, or with the part of one that the range says.</summary>
    public void AnswerFile(
        string request, byte[] content, string contentType, string fileName, ContentRangeHeaderValue? range = null) =>
        _answers[request] = () => new HttpResponseMessage(range is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        {
            Content = new ByteArrayContent(content)
            {
                Headers =
                {
                    ContentType = new(contentType),
                    ContentRange = range,
                    ContentDisposition = new("attachment") { FileNameStar = fileName }
                }
            }
        };

    /// <summary>Refuses a request with a ProblemDetails, as the Api does.</summary>
    public void Refuse(string request, HttpStatusCode status, object problem) =>
        _answers[request] = () => new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(problem, problem.GetType(), new("application/problem+json"))
        };

    public HttpClient CreateClient(string name) =>
        new(this, disposeHandler: false) { BaseAddress = new Uri("http://api.test/") };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (IsDown)
        {
            throw new HttpRequestException("Connection refused.");
        }

        LastRange = request.Headers.Range?.ToString();
        var key = $"{request.Method} {request.RequestUri!.AbsolutePath.TrimStart('/')}";
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add($"{key}{request.RequestUri.Query} {body}".TrimEnd());

        return _answers.TryGetValue(key, out var answer)
            ? answer()
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
