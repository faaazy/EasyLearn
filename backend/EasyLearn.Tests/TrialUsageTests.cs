using System.Text.Json;
using EasyLearn.Api.Conversations;

namespace EasyLearn.Tests;

public sealed class TrialUsageTests
{
    private static readonly LessonContext Context = new("lesson", "en", "ru", "secret-method", 1, null, []);
    private static readonly ProviderRoute First = new("first", true, true, "private", 0m);
    private static readonly ProviderRoute Second = First with { Model = "second" };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecountsAndLogsEachRouteWithoutLessonData(bool fits)
    {
        var log = new List<TrialUsage>();
        var budget = new TrialBudget(100, 25, (model, _) => model == "first" || fits ? 75 : 76);
        var trial = new ProviderTrial(Context, budget, usage => { log.Add(usage); return Task.CompletedTask; }, (route, request, _) =>
        {
            Assert.Equal(25, request.MaxOutputTokens);
            if (route == First) throw new TimeoutException("secret-error");
            Assert.True(fits);
            return Task.FromResult(new TrialResponse("""{"Task":"secret-response"}""", 72, 9, 0m));
        });
        var result = await trial.Run(First, Second, "secret-answer", default, true);
        Assert.Equal(fits ? TrialStatus.Completed : TrialStatus.Blocked, result.Status);
        Assert.Equal(2, log.Count);
        Assert.Equal(new TrialUsage("first", "ContinueLesson", log[0].DurationMs, TrialStatus.RetryLater,
            null, null, null), log[0]);
        Assert.Equal(new TrialUsage("second", "ContinueLesson", log[1].DurationMs, result.Status,
            fits ? 72 : 0, fits ? 9 : 0, 0m), log[1]);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(log));
    }

    [Fact]
    public async Task MalformedPayloadStillRecordsReportedCostWithoutInventingCounts()
    {
        var log = new List<TrialUsage>();
        var trial = new ProviderTrial(Context, new(100, 25, (_, _) => 70), usage => { log.Add(usage); return Task.CompletedTask; },
            (_, _, _) => Task.FromResult(new TrialResponse("invalid", CostUsd: 0.02m)));
        await trial.Run(First with { MaxCostUsd = 0.03m, FreeConfirmed = false }, null, "example", default, true, 1m);
        var entry = Assert.Single(log);
        Assert.Equal(TrialStatus.InvalidResponse, entry.Status);
        Assert.Equal(0.02m, entry.CostUsd);
        Assert.Null(entry.InputTokens);
        Assert.Null(entry.OutputTokens);
    }

    [Fact]
    public async Task CancellationDuringCallIsRecordedOnce()
    {
        using var source = new CancellationTokenSource();
        var log = new List<TrialUsage>();
        var trial = new ProviderTrial(Context, new(100, 25, (_, _) => 70), usage => { log.Add(usage); return Task.CompletedTask; }, (_, _, ct) =>
        {
            source.Cancel();
            return Task.FromCanceled<TrialResponse>(ct);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            trial.Run(First, Second, "example", source.Token, true));
        Assert.Equal(TrialStatus.Cancelled, Assert.Single(log).Status);
    }
}
