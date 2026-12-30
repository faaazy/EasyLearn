using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Authentication;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace EasyLearn.Api;

internal sealed class Readiness(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime,
    ILogger<Readiness> logger)
{
    private static readonly TimeSpan ResponseLimit = TimeSpan.FromSeconds(3);
    private readonly Lock gate = new();
    private Task<bool>? probe;
    private long? slowSuccessAt;

    internal async Task<IResult> CheckAsync(CancellationToken ct)
    {
        Task<bool> current;
        lock (gate)
        {
            var recent = slowSuccessAt is long at && Stopwatch.GetElapsedTime(at) < TimeSpan.FromSeconds(5);
            if (probe is null || (probe.IsCompleted && !recent))
                probe = ProbeAsync();
            current = probe;
        }

        try
        {
            if (await current.WaitAsync(ResponseLimit, ct))
                return Results.Ok(new HealthStatus("ready"));
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            logger.LogWarning("Database readiness ({Reason})", "db_probe_pending");
        }
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private async Task<bool> ProbeAsync()
    {
        var timer = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        // Release the lock before resolving EF services. The probe may outlive the HTTP request.
        await Task.Yield();
        var stage = "connect";
        string? reason;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<LearningDb>>();
            // Keep provider diagnostics out of the logs even when the history query fails.
            var quietOptions = new DbContextOptionsBuilder<LearningDb>(options)
                .UseLoggerFactory(NullLoggerFactory.Instance).Options;
            await using var db = new LearningDb(quietOptions, new CurrentOwner(Guid.Empty));
            await db.Database.GetDbConnection().OpenAsync(deadline.Token);
            stage = "migrations";
            var pending = await db.Database.GetPendingMigrationsAsync(deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            reason = pending.Any() ? "pending_migrations" : null;
        }
        catch (Exception error)
        {
            reason = FailureCode(error);
        }

        if (reason is not null)
        {
            logger.LogWarning("Database readiness failed ({Reason}) at {Stage} after {ElapsedMs} ms",
                reason, stage, timer.ElapsedMilliseconds);
            return false;
        }

        if (timer.Elapsed >= ResponseLimit)
        {
            lock (gate)
                slowSuccessAt = Stopwatch.GetTimestamp();
            logger.LogInformation("Database readiness succeeded after {ElapsedMs} ms", timer.ElapsedMilliseconds);
        }
        return true;
    }

    internal static string FailureCode(Exception error) => error switch
    {
        PostgresException { SqlState: "28P01" or "28000" } => "db_authentication",
        PostgresException { SqlState: "42501" } => "db_permission",
        AuthenticationException => "db_tls",
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData }
            => "db_dns",
        SocketException { SocketErrorCode: SocketError.TimedOut } or TimeoutException or OperationCanceledException
            => "db_timeout",
        SocketException => "db_network",
        ArgumentException => "db_configuration",
        { InnerException: { } inner } => FailureCode(inner),
        InvalidOperationException => "db_configuration",
        _ => "db_unavailable"
    };
}
