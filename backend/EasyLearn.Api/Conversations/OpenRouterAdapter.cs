using System.Net.Http.Headers;
using System.Text.Json;

namespace EasyLearn.Api.Conversations;

// Local contract tests only. Pin a single server-approved model independently of the trial request.
internal sealed class OpenRouterAdapter : IDisposable
{
    private static readonly JsonSerializerOptions EnvelopeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowDuplicateProperties = false
    };
    private readonly HttpClient client;
    private readonly string approvedModel;

    internal OpenRouterAdapter(HttpMessageHandler handler, string apiKey, string approvedModel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedModel);
        if (!IsFreeModel(approvedModel)) throw new ArgumentException(nameof(approvedModel));
        this.approvedModel = approvedModel;
        if (handler is HttpClientHandler standard) standard.AllowAutoRedirect = false;
        if (handler is SocketsHttpHandler sockets) sockets.AllowAutoRedirect = false;
        client = new HttpClient(handler) { MaxResponseContentBufferSize = 256 * 1024 };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
    }

    private static bool IsFreeModel(string model)
    {
        const string suffix = ":free";
        return model.EndsWith(suffix, StringComparison.Ordinal)
            && model[..^suffix.Length].Split('/') is [var owner, var name]
            && !owner.Equals("openrouter", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("auto", StringComparison.OrdinalIgnoreCase)
            && ValidSegment(owner) && ValidSegment(name);
    }

    private static bool ValidSegment(string value) =>
        value is { Length: > 0 and <= 128 } && char.IsAsciiLetterOrDigit(value[0])
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        && !value.Contains("..", StringComparison.Ordinal);

    internal async Task<TrialResponse> Invoke(ProviderRoute route, TrialRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (route.Model != approvedModel || !route.Allowed || !route.FreeConfirmed || route.MaxCostUsd != 0m
            || string.IsNullOrWhiteSpace(route.Privacy) || request.MaxOutputTokens <= 0)
            throw new HttpRequestException();

        var body = new
        {
            model = approvedModel,
            messages = new[]
            {
                new { role = "system", content = LessonPrompt.Instructions },
                new { role = "user", content = request.Json }
            },
            max_tokens = request.MaxOutputTokens,
            store = false,
            provider = new
            {
                allow_fallbacks = false, require_parameters = true, data_collection = "deny", zdr = true,
                max_price = new { prompt = 0, completion = 0, request = 0 }
            },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "ContinueLesson",
                    strict = true,
                    schema = new
                    {
                        type = "object",
                        properties = new { Task = new { type = "string" } },
                        required = new[] { "Task" },
                        additionalProperties = false
                    }
                }
            }
        };
        using var response = await client.PostAsJsonAsync("https://openrouter.ai/api/v1/chat/completions",
            body, JsonSerializerOptions.Default, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(null, null, response.StatusCode);

        var envelope = await response.Content.ReadFromJsonAsync<Envelope>(EnvelopeOptions, ct);
        var usage = envelope?.Usage;
        var json = envelope is { Error: null } && envelope.Model == approvedModel && usage?.Cost is null or 0m
            && envelope.Choices is [{ FinishReason: "stop", Error: null,
                Message: { Role: "assistant", Content: { } text, Refusal: null } }] ? text : "";
        return new TrialResponse(json, Count(usage?.PromptTokens), Count(usage?.CompletionTokens),
            usage?.Cost >= 0 ? usage.Cost : null);
    }

    private static int? Count(int? tokens) => tokens >= 0 ? tokens : null;

    private sealed record Envelope(string? Model, Choice[]? Choices, Usage? Usage, JsonElement? Error);
    private sealed record Choice(string? FinishReason, Message? Message, JsonElement? Error);
    private sealed record Message(string? Role, string? Content, string? Refusal);
    private sealed record Usage(int? PromptTokens, int? CompletionTokens, decimal? Cost);

    public void Dispose() => client.Dispose();
}
