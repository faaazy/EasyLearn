using System.Net.Sockets;
using System.Security.Authentication;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace EasyLearn.Api;

internal static class Readiness
{
    internal static async Task<IResult> CheckAsync(DbContextOptions<LearningDb> options,
        CurrentOwner owner, ILogger<LearningDb> logger, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        // A stalled TLS handshake can outlive cancellation until the driver timeout.
        // The probe owns its context until the database operation actually finishes.
        string? reason;
        try
        {
            reason = await ProbeAsync(options, owner, deadline.Token).WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            reason = "db_timeout";
        }

        if (reason is null)
            return Results.Ok(new HealthStatus("ready"));

        logger.LogWarning("Database readiness failed ({Reason})", reason);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<string?> ProbeAsync(DbContextOptions<LearningDb> options,
        CurrentOwner owner, CancellationToken ct)
    {
        try
        {
            // Keep provider diagnostics out of the logs even when the history query fails.
            var quietOptions = new DbContextOptionsBuilder<LearningDb>(options)
                .UseLoggerFactory(NullLoggerFactory.Instance).Options;
            await using var db = new LearningDb(quietOptions, owner);
            await db.Database.GetDbConnection().OpenAsync(ct);
            if (!(await db.Database.GetPendingMigrationsAsync(ct)).Any())
                return null;
            return "pending_migrations";
        }
        catch (Exception error)
        {
            return ct.IsCancellationRequested ? "db_timeout" : FailureCode(error);
        }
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
