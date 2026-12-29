using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace EasyLearn.Api.Conversations;

internal enum TrialStatus { Blocked, Completed, RetryLater, InvalidResponse, Cancelled, Failed }
internal sealed record TrialResult(TrialStatus Status, string? Task = null);
internal sealed record TrialRequest(string Json, int MaxOutputTokens);
internal sealed record TrialResponse(string Json, int? InputTokens = null, int? OutputTokens = null,
    decimal? CostUsd = null);
internal sealed record TrialUsage(string Model, string Operation, long DurationMs, TrialStatus Status,
    int? InputTokens, int? OutputTokens, decimal? CostUsd);

// Local simulations only. Never invoke a provider inside the message transaction.
internal sealed class ProviderTrial(LessonContext context, TrialBudget budget, Func<TrialUsage, Task> recordUsage,
    Func<ProviderRoute, TrialRequest, CancellationToken, Task<TrialResponse>> invoke)
{
    public async Task<TrialResult> Run(ProviderRoute primary, ProviderRoute? fallback, string input,
        CancellationToken ct, bool externalAllowed = false, decimal budgetUsd = 0m)
    {
        ct.ThrowIfCancellationRequested();
        if (!ProviderPolicy.CanUse(primary, externalAllowed, budgetUsd))
            return await Block(primary);

        var route = primary;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var json = budget.Fit(route.Model, context, input);
            if (json is null) return await Block(route);
            ct.ThrowIfCancellationRequested();
            var start = Stopwatch.GetTimestamp();
            var status = TrialStatus.Failed;
            TrialResponse? response = null;
            try
            {
                response = await invoke(route, new TrialRequest(json, budget.MaxOutputTokens), ct);
                ct.ThrowIfCancellationRequested();
                var reply = JsonSerializer.Deserialize<Reply>(response.Json, ReplyOptions);
                if (reply?.Task is { Length: <= 4000 } task && !string.IsNullOrWhiteSpace(task)
                    && !task.Contains('\0'))
                    return new(status = TrialStatus.Completed, task);
                return new(status = TrialStatus.InvalidResponse);
            }
            catch (JsonException) { return new(status = TrialStatus.InvalidResponse); }
            catch (Exception error) when (error is HttpRequestException or TimeoutException or OperationCanceledException)
            {
                if (ct.IsCancellationRequested)
                {
                    status = TrialStatus.Cancelled;
                    ct.ThrowIfCancellationRequested();
                }
                status = TrialStatus.RetryLater;
                var transient = error is TimeoutException or OperationCanceledException
                    or HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout };
                if (!transient || route != primary || fallback is null
                    || !ProviderPolicy.CanFallback(primary, fallback, externalAllowed))
                    return new(status);
            }
            finally
            {
                await recordUsage(new(route.Model, "ContinueLesson", (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                    status, response?.InputTokens, response?.OutputTokens, response?.CostUsd));
            }
            route = fallback;
        }
    }

    private async Task<TrialResult> Block(ProviderRoute route)
    {
        await recordUsage(new(route.Model, "ContinueLesson", 0, TrialStatus.Blocked, 0, 0, 0m));
        return new(TrialStatus.Blocked);
    }

    private static readonly JsonSerializerOptions ReplyOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Reply(string Task);
}
