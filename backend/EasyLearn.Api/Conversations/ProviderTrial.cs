using System.Net;
using System.Text.Json;

namespace EasyLearn.Api.Conversations;

internal enum TrialStatus { Blocked, Completed, RetryLater, InvalidResponse }
internal sealed record TrialResult(TrialStatus Status, string? Task = null);

// Local adapter contract only. Never invoke a provider inside the message transaction.
internal sealed class ProviderTrial(Func<ProviderRoute, string, CancellationToken, Task<string>> invoke)
{
    public async Task<TrialResult> Run(ProviderRoute primary, ProviderRoute? fallback, string input,
        CancellationToken ct, bool externalAllowed = false, decimal budgetUsd = 0m)
    {
        if (!ProviderPolicy.CanUse(primary, externalAllowed, budgetUsd))
            return new(TrialStatus.Blocked);

        var route = primary;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var json = await invoke(route, input, ct);
                ct.ThrowIfCancellationRequested();
                var reply = JsonSerializer.Deserialize<Reply>(json);
                return reply?.Task is { Length: <= 4000 } task && !string.IsNullOrWhiteSpace(task)
                    && !task.Contains('\0') ? new(TrialStatus.Completed, task) : new(TrialStatus.InvalidResponse);
            }
            catch (JsonException) { return new(TrialStatus.InvalidResponse); }
            catch (Exception error) when (error is HttpRequestException or TimeoutException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                var transient = error is TimeoutException or OperationCanceledException
                    or HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout };
                if (!transient || route != primary || fallback is null
                    || !ProviderPolicy.CanFallback(primary, fallback, externalAllowed))
                    return new(TrialStatus.RetryLater);
                route = fallback;
            }
        }
    }

    private sealed record Reply(string Task);
}
