using System.Text.Json;

namespace EasyLearn.Api.Conversations;

// Exercised only with a local test handler. ProviderTrial owns policy, retry and Task validation.
internal sealed class GeminiAdapter : IDisposable
{
    private static readonly JsonSerializerOptions EnvelopeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false
    };
    private readonly HttpClient client;

    internal GeminiAdapter(HttpMessageHandler handler, string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        // A redirect must never forward the custom key header or the lesson to another origin.
        if (handler is HttpClientHandler standard) standard.AllowAutoRedirect = false;
        if (handler is SocketsHttpHandler sockets) sockets.AllowAutoRedirect = false;
        client = new HttpClient(handler) { MaxResponseContentBufferSize = 256 * 1024 };
        client.DefaultRequestHeaders.Add("x-goog-api-key", apiKey);
    }

    internal static bool IsValidModel(string model) =>
        model is { Length: > 0 and <= 128 } && char.IsAsciiLetterOrDigit(model[0])
        && model.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        && !model.Contains("..", StringComparison.Ordinal);

    internal async Task<TrialResponse> Invoke(ProviderRoute route, TrialRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsValidModel(route.Model) || request.MaxOutputTokens <= 0) throw new HttpRequestException();
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{route.Model}:generateContent";
        var body = new
        {
            systemInstruction = new { parts = new[] { new { text = LessonPrompt.Instructions } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = request.Json } } } },
            generationConfig = new
            {
                maxOutputTokens = request.MaxOutputTokens,
                responseMimeType = "application/json",
                responseJsonSchema = new
                {
                    type = "object",
                    properties = new { Task = new { type = "string" } },
                    required = new[] { "Task" },
                    additionalProperties = false
                }
            }
        };
        // Preserve the case-sensitive "Task" schema property.
        using var response = await client.PostAsJsonAsync(url, body, JsonSerializerOptions.Default, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(null, null, response.StatusCode);

        var envelope = await response.Content.ReadFromJsonAsync<Envelope>(EnvelopeOptions, ct);
        var usage = envelope?.UsageMetadata;
        var json = envelope?.Candidates is
            [{ FinishReason: "STOP", Content.Parts: [{ Text: { } text, Thought: false }] }] ? text : "";
        // Keep available usage even when a refusal or a truncated answer fails Task validation.
        return new TrialResponse(json, Count(usage?.PromptTokenCount), Count(usage?.CandidatesTokenCount));
    }

    private static int? Count(int? tokens) => tokens >= 0 ? tokens : null;

    private sealed record Envelope(Candidate[]? Candidates, Usage? UsageMetadata);
    private sealed record Candidate(string? FinishReason, Content? Content);
    private sealed record Content(Part[]? Parts);
    private sealed record Part(string? Text, bool Thought);
    private sealed record Usage(int? PromptTokenCount, int? CandidatesTokenCount);

    public void Dispose() => client.Dispose();
}
