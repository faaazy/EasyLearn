using System.Net;
using EasyLearn.Api.Conversations;

namespace EasyLearn.Tests;

public class ProviderTrialTests
{
    private static readonly ProviderRoute Primary = new("first", true, true, "private", 0m);
    private static readonly ProviderRoute Backup = Primary with { Model = "second" };
    private static readonly LessonContext Context = new("lesson", "en", "ru", "method", 1, null, []);

    private static ProviderTrial CreateTrial(Func<ProviderRoute, string, CancellationToken, Task<string>> invoke) =>
        new(Context, new TrialBudget(1000, 100, (_, _) => 10), _ => Task.CompletedTask, async (route, request, ct) =>
        {
            var answer = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(request.Json)
                .GetProperty("Answer").GetString()!;
            return new TrialResponse(await invoke(route, answer, ct));
        });

    [Fact]
    public async Task DeniedRequestsNeverReachEitherAdapter()
    {
        var trial = CreateTrial((_, _, _) => throw new InvalidOperationException());
        Assert.Equal(TrialStatus.Blocked, (await trial.Run(Primary, Backup, "example", default)).Status);
        foreach (var price in new decimal?[] { null, 1m })
            Assert.Equal(TrialStatus.Blocked, (await trial.Run(Primary with { MaxCostUsd = price },
                Backup, "example", default, true)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTransientFailuresCanUseApprovedBackup(bool timeout)
    {
        var calls = new List<string>();
        var trial = CreateTrial((route, input, _) =>
        {
            calls.Add(route.Model);
            Assert.Equal("example", input);
            if (route == Primary)
            {
                if (timeout) throw new TimeoutException();
                throw new HttpRequestException("private", null, HttpStatusCode.TooManyRequests);
            }
            return Task.FromResult("""{"Task":"next"}""");
        });
        Assert.Equal(new TrialResult(TrialStatus.Completed, "next"),
            await trial.Run(Primary, Backup, "example", default, true));
        Assert.Equal(new[] { "first", "second" }, calls);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("""{"Task":"next","Task":"replace"}""")]
    [InlineData("""{"Task":"next","command":"unexpected"}""")]
    [InlineData("{}")]
    [InlineData("""{"Task":" "}""")]
    public async Task RejectsMalformedReplyWithoutRetry(string json)
    {
        var trial = CreateTrial((route, _, _) =>
        {
            Assert.Equal(Primary, route);
            return Task.FromResult(json);
        });
        Assert.Equal(new TrialResult(TrialStatus.InvalidResponse),
            await trial.Run(Primary, Backup, "example", default, true));
    }

    [Fact]
    public async Task StopsAfterOneBackupAndReturnsNoSensitiveDetails()
    {
        var calls = 0;
        var trial = CreateTrial((_, input, _) =>
        {
            calls++;
            throw new TimeoutException(input);
        });
        Assert.Equal(new TrialResult(TrialStatus.RetryLater),
            await trial.Run(Primary, Backup, "private", default, true));
        Assert.Equal(2, calls);
        await trial.Run(Primary, Backup with { Privacy = "other" }, "private", default, true);
        Assert.Equal(3, calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            trial.Run(Primary, Backup, "example", new CancellationToken(true), true));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task ServiceErrorDoesNotTriggerFallback()
    {
        var trial = CreateTrial((route, _, _) =>
        {
            Assert.Equal(Primary, route);
            throw new HttpRequestException("private", null, HttpStatusCode.ServiceUnavailable);
        });
        Assert.Equal(new TrialResult(TrialStatus.RetryLater),
            await trial.Run(Primary, Backup, "example", default, true));
    }
}
