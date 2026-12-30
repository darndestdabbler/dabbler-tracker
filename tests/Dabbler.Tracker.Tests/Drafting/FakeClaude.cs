using System.Net;
using System.Text;
using System.Text.Json;

namespace Dabbler.Tracker.Tests.Drafting;

/// <summary>Stands in for the Claude API and keeps the last request.</summary>
public sealed class FakeClaude : HttpMessageHandler
{
    public Func<HttpResponseMessage> Respond { get; set; } = () => throw new InvalidOperationException();

    public int Requests { get; private set; }

    public string? ApiKey { get; private set; }

    public JsonElement Sent { get; private set; }

    /// <summary>Answers with this text from now on.</summary>
    public void Says(string text, string stopReason = "end_turn")
    {
        var message = JsonSerializer.Serialize(new
        {
            id = "msg_1",
            type = "message",
            role = "assistant",
            model = "claude-opus-5-6",
            content = new[] { new { type = "text", text } },
            stop_reason = stopReason,
            usage = new { input_tokens = 1, output_tokens = 1 }
        });
        Respond = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(message, Encoding.UTF8, "application/json")
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Requests++;
        ApiKey = request.Headers.Authorization?.Parameter;
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        Sent = body.RootElement.Clone();
        return Respond();
    }
}
