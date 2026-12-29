using System.Net;
using System.Text.Json;
using EasyLearn.Api.Conversations;

namespace EasyLearn.Tests;

public sealed class OpenRouterAdapterTests
{
    private const string Key = "synthetic-key";
    private const string Model = "lab/tutor:free";
    private const string Success = """
        {"model":"lab/tutor:free","choices":[{"finish_reason":"stop",
        "message":{"role":"assistant","content":"{\"Task\":\"next\"}"}}],
        "usage":{"prompt_tokens":12,"completion_tokens":3,"cost":0}}
        """;
    private static readonly ProviderRoute Route = new(Model, true, true, "test", 0m);
    private static readonly LessonContext Lesson = new("lesson", "en", "ru", "test-method", 2, "last", []);
    private static readonly TrialBudget Budget = new(1000, 120, (_, _) => 30);

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => send(request, ct);
    }

    private static HttpResponseMessage Reply(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private static ProviderTrial Trial(OpenRouterAdapter adapter, List<TrialUsage> log) =>
        new(Lesson, Budget, usage => { log.Add(usage); return Task.CompletedTask; }, adapter.Invoke);

    [Fact]
    public async Task PinsModelAndPrivacyControlsAndRequestsStrictTask()
    {
        using var adapter = new OpenRouterAdapter(new Stub(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal($"Bearer {Key}", request.Headers.Authorization!.ToString());
            var body = await request.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Key, body);
            var root = JsonSerializer.Deserialize<JsonElement>(body);
            Assert.Equal(Model, root.GetProperty("model").GetString());
            Assert.False(root.TryGetProperty("models", out _));
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.Equal(120, root.GetProperty("max_tokens").GetInt32());
            var provider = root.GetProperty("provider");
            Assert.False(provider.GetProperty("allow_fallbacks").GetBoolean());
            Assert.True(provider.GetProperty("require_parameters").GetBoolean());
            Assert.True(provider.GetProperty("zdr").GetBoolean());
            Assert.Equal("deny", provider.GetProperty("data_collection").GetString());
            foreach (var unit in new[] { "prompt", "completion", "request" })
                Assert.Equal(0, provider.GetProperty("max_price").GetProperty(unit).GetInt32());
            var messages = root.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Equal(LessonPrompt.Instructions, messages[0].GetProperty("content").GetString());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Equal(Budget.Fit(Model, Lesson, "example"), messages[1].GetProperty("content").GetString());
            var format = root.GetProperty("response_format");
            Assert.Equal("json_schema", format.GetProperty("type").GetString());
            Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
            var schema = format.GetProperty("json_schema").GetProperty("schema");
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal("Task", Assert.Single(schema.GetProperty("required").EnumerateArray()).GetString());
            Assert.Equal("string", schema.GetProperty("properties").GetProperty("Task").GetProperty("type").GetString());
            return Reply(Success);
        }), Key, Model);
        var log = new List<TrialUsage>();
        var result = await Trial(adapter, log).Run(Route, null, "example", default, true);
        Assert.Equal(new TrialResult(TrialStatus.Completed, "next"), result);
        var usage = Assert.Single(log);
        Assert.Equal(12, usage.InputTokens);
        Assert.Equal(3, usage.OutputTokens);
        Assert.Equal(0m, usage.CostUsd);
    }

    [Theory]
    [InlineData("openrouter/auto:free")]
    [InlineData("openrouter/free:free")]
    [InlineData("lab/auto:free")]
    [InlineData("lab/tutor")]
    [InlineData("lab/tutor:online:free")]
    [InlineData("lab/../other:free")]
    [InlineData("lab/tutor:free ")]
    public void RejectsAutomaticAndNonFreeModelsAtConfiguration(string model)
    {
        using var handler = new Stub((_, _) => throw new InvalidOperationException());
        Assert.Throws<ArgumentException>(() => new OpenRouterAdapter(handler, Key, model));
    }

    [Fact]
    public async Task CannotOverrideApprovalBeforeSend()
    {
        using var adapter = new OpenRouterAdapter(new Stub((_, _) => throw new InvalidOperationException()), Key, Model);
        foreach (var route in new[]
        {
            Route with { Model = "lab/other:free" }, Route with { Model = "LAB/tutor:free" },
            Route with { Allowed = false }, Route with { FreeConfirmed = false },
            Route with { MaxCostUsd = null }, Route with { MaxCostUsd = 1m }
        })
            await Assert.ThrowsAsync<HttpRequestException>(() => adapter.Invoke(route, new("{}", 10), default));
    }

    [Theory]
    [InlineData(Model, "lab/other:free")]
    [InlineData("stop", "length")]
    [InlineData("assistant", "user")]
    [InlineData("Task", "task")]
    [InlineData("\"cost\":0", "\"cost\":0.001")]
    public async Task RejectsInvalidResponseAndPreservesReportedUsage(string field, string replacement)
    {
        using var adapter = new OpenRouterAdapter(new Stub((_, _) =>
            Task.FromResult(Reply(Success.Replace(field, replacement)))), Key, Model);
        var log = new List<TrialUsage>();
        var result = await Trial(adapter, log).Run(Route, null, "example", default, true);
        Assert.Equal(new TrialResult(TrialStatus.InvalidResponse), result);
        var usage = Assert.Single(log);
        Assert.Equal(12, usage.InputTokens);
        Assert.Equal(field == "\"cost\":0" ? 0.001m : 0m, usage.CostUsd);
    }

    [Fact]
    public async Task PreservesRateLimitStatusWithoutReturningProviderText()
    {
        using var adapter = new OpenRouterAdapter(new Stub((_, _) =>
            Task.FromResult(Reply("secret", HttpStatusCode.TooManyRequests))), Key, Model);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => adapter.Invoke(Route, new("{}", 10), default));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.DoesNotContain("secret", error.Message);
    }
}
