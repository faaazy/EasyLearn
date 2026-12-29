using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

public sealed class ReservedLessonTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private static WebApplicationFactory<Program> Simulate(WebApplicationFactory<Program> app,
        Func<ProviderRoute, TrialRequest, CancellationToken, Task<TrialResponse>> invoke) =>
        app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddScoped<IAiGateway>(s => new TrialGateway(
                s.GetRequiredService<DbContextOptions<LearningDb>>(), s.GetRequiredService<CurrentOwner>(),
                new TrialBudget(1000, 100, (_, _) => 40),
                new ProviderRoute("gemini-test", true, true, "local", 0m), null, invoke, true))));

    private static async Task<(Guid Course, string Branch)> Lesson(HttpClient client)
    {
        var courses = await client.GetFromJsonAsync<JsonElement>("/api/courses");
        var course = courses[0].GetProperty("id").GetGuid();
        var branches = await client.GetFromJsonAsync<JsonElement>($"/api/courses/{course}/conversations");
        var id = branches.EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "lesson").GetProperty("id");
        return (course, $"/api/conversations/{id}");
    }

    private sealed class LocalGemini : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var prompt = body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString();
            var data = JsonSerializer.Deserialize<JsonElement>(prompt!);
            Assert.Contains("under the name", data.GetProperty("LastTask").GetString());
            Assert.Equal("ru", data.GetProperty("ExplanationLanguage").GetString());
            Assert.Contains("по одной ошибке", data.GetProperty("Method").GetString());
            Assert.Equal("Under the name Lee", data.GetProperty("Answer").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    candidates = new[] { new { finishReason = "STOP", content = new
                    { parts = new[] { new { text = """{"Task":"Верно. Теперь попросите ключ."}""" } } } } },
                    usageMetadata = new { promptTokenCount = 40, candidatesTokenCount = 8 }
                })
            };
        }
    }

    [Fact]
    public async Task SimulatedGeminiContinuesDemoAndReplayDoesNotInvokeTwice()
    {
        await using var app = database.CreateApp();
        using var demo = app.CreateClient();
        var (_, branch) = await Lesson(demo);
        var handler = new LocalGemini();
        using var adapter = new GeminiAdapter(handler, "synthetic");
        await using var simulated = Simulate(app, adapter.Invoke);
        using var client = simulated.CreateClient();
        var send = new { clientMessageId = Guid.NewGuid(), text = "Under the name Lee" };
        (await client.PostAsJsonAsync(branch + "/messages", send)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(branch + "/messages", send)).EnsureSuccessStatusCode();
        Assert.Equal(1, handler.Calls);
        var history = await demo.GetFromJsonAsync<JsonElement>(branch + "/messages");
        Assert.Equal(5, history.GetProperty("items").GetArrayLength());
        Assert.Equal("Верно. Теперь попросите ключ.", history.GetProperty("items")[4].GetProperty("text").GetString());
        var entry = Assert.Single((await demo.GetFromJsonAsync<UsageJournal.Entry[]>(branch + "/usage"))!);
        Assert.Equal(40, entry.InputTokens);
        Assert.Equal(8, entry.OutputTokens);
    }

    [Fact]
    public async Task WaitingReleasesLockAndChangedMethodInvalidatesReply()
    {
        await using var app = database.CreateApp();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var simulated = Simulate(app, async (_, _, ct) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await finish.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new TrialResponse("""{"Task":"next"}""");
        });
        using var client = simulated.CreateClient();
        var (course, branch) = await Lesson(client);
        var send = new { clientMessageId = Guid.NewGuid(), text = "example" };
        var first = client.PostAsJsonAsync(branch + "/messages", send);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var concurrent = await client.PostAsJsonAsync(branch + "/messages", send).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, concurrent.StatusCode);
            Assert.Equal(1, calls);
            (await client.PatchAsJsonAsync($"/api/courses/{course}/profile",
                new { method = "New method", note = "" })).EnsureSuccessStatusCode();
        }
        finally { finish.TrySetResult(); }
        Assert.Equal(HttpStatusCode.Conflict, (await first).StatusCode);
        var history = await client.GetFromJsonAsync<JsonElement>(branch + "/messages");
        Assert.Equal(3, history.GetProperty("items").GetArrayLength());
        (await client.PostAsJsonAsync(branch + "/messages", send)).EnsureSuccessStatusCode();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TimeoutDoesNotAppendHalfATurnOrBlockRetry()
    {
        await using var app = database.CreateApp();
        var calls = 0;
        await using var simulated = Simulate(app, (_, _, _) => ++calls == 1
            ? throw new TimeoutException("private")
            : Task.FromResult(new TrialResponse("""{"Task":"next"}""")));
        using var client = simulated.CreateClient();
        var (_, branch) = await Lesson(client);
        var send = new { clientMessageId = Guid.NewGuid(), text = "example" };
        var response = await client.PostAsJsonAsync(branch + "/messages", send);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
        (await client.PostAsJsonAsync(branch + "/messages", send)).EnsureSuccessStatusCode();
        Assert.Equal(2, calls);
        var history = await client.GetFromJsonAsync<JsonElement>(branch + "/messages");
        Assert.Equal(5, history.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task ExpiredAttemptCannotPublishOrReleaseItsReplacement()
    {
        await using var app = database.CreateApp();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var simulated = Simulate(app, async (_, _, ct) =>
        {
            entered.TrySetResult();
            await finish.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new TrialResponse("""{"Task":"stale"}""");
        });
        using var client = simulated.CreateClient();
        var (_, branch) = await Lesson(client);
        var id = Guid.Parse(branch.Split('/').Last());
        var send = new { clientMessageId = Guid.NewGuid(), text = "example" };
        var first = client.PostAsJsonAsync(branch + "/messages", send);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using var scope = simulated.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var state = db.ConversationStates.Where(s => s.ConversationId == id);
        var successor = Guid.NewGuid();
        try
        {
            Assert.Equal(1, await state.ExecuteUpdateAsync(set => set.SetProperty(s => s.AttemptId, successor)));
        }
        finally { finish.TrySetResult(); }
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await first).StatusCode);
        Assert.Equal(successor, (await state.AsNoTracking().SingleAsync()).AttemptId);
        Assert.Equal(3, await db.Messages.CountAsync(m => m.ConversationId == id));

        await state.ExecuteUpdateAsync(set => set.SetProperty(s => s.AttemptExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        (await client.PostAsJsonAsync(branch + "/messages", send)).EnsureSuccessStatusCode();
        Assert.Null((await state.AsNoTracking().SingleAsync()).AttemptId);
    }
}
