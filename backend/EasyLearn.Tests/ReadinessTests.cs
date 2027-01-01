using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using EasyLearn.Api;
using EasyLearn.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace EasyLearn.Tests;

public sealed class ReadinessTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task MissingDatabaseFailsReadinessButNotLiveness()
    {
        await using var app = database.CreateAppWithMissingDatabase();
        await AssertUnavailable(app, "db_unavailable");
    }

    [Fact]
    public async Task ProductionReportsPendingMigrationsOnAnEmptyDatabase()
    {
        await using var app = database.CreateApp(environment: "Production");
        await AssertUnavailable(app, "pending_migrations");
    }

    [Fact]
    public async Task InvalidConnectionStringDoesNotExposeCredentialsOrParserErrors()
    {
        await using var app = database.CreateApp(environment: "Production");
        await using var invalid = app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=synthetic-host;Password=synthetic-secret;Port=synthetic-port"
            })));
        await AssertUnavailable(invalid, "db_configuration");
    }

    [Fact]
    public async Task SlowConnectionIsPendingUntilTheDatabaseActuallyFails()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using var app = database.CreateApp(environment: "Production");
        var logs = new Logs();
        await using var stalled = app.WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(logs));
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = $"Host=127.0.0.1;Port={port};Username=test;Database=test;" +
                        "SSL Mode=VerifyFull;GSS Encryption Mode=Disable;Pooling=false;Timeout=30"
                }));
        });

        using var client = stalled.CreateClient();
        var check = client.GetAsync("/health/ready");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        using var response = await check.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("db_probe_pending", await response.Content.ReadAsStringAsync());
        Assert.Contains(logs.Messages, entry => entry.Text.Contains("db_probe_pending"));
        Assert.False(logs.Failure.Task.IsCompleted);

        // PostgreSQL refuses the TLS upgrade only after the HTTP request has ended.
        await peer.GetStream().WriteAsync("N"u8.ToArray(), timeout.Token);
        var failure = await logs.Failure.Task.WaitAsync(timeout.Token);
        Assert.Contains("connect", failure);
        Assert.DoesNotContain("db_timeout", failure);
    }

    private static async Task AssertUnavailable(WebApplicationFactory<Program> app, string reason)
    {
        var logs = new Logs();
        await using var captured = app.WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(logs)));
        using var client = captured.CreateClient();
        (await client.GetAsync("/health/live")).EnsureSuccessStatusCode();
        using var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(reason, body);
        Assert.Contains(logs.Messages, entry => entry.Level == LogLevel.Warning && entry.Text.Contains(reason));
        foreach (var text in logs.Messages.Select(entry => entry.Text).Append(body))
        {
            Assert.DoesNotContain("synthetic-", text);
            Assert.DoesNotContain("easylearn_test_", text);
        }
    }

    [Theory]
    [InlineData("28P01", "db_authentication")]
    [InlineData("28000", "db_authentication")]
    [InlineData("42501", "db_permission")]
    public void PostgresErrorsUseSqlStateOnly(string sqlState, string expected)
    {
        var error = new PostgresException("synthetic-secret", "ERROR", "ERROR", sqlState);
        Assert.Equal(expected, Readiness.FailureCode(error));
    }

    [Fact]
    public void WrappedConnectionErrorsUseDistinctSafeCodes()
    {
        static string Code(Exception cause) => Readiness.FailureCode(new NpgsqlException("synthetic-secret", cause));
        Assert.Equal("db_tls", Code(new AuthenticationException()));
        Assert.Equal("db_dns", Code(new SocketException((int)SocketError.HostNotFound)));
        Assert.Equal("db_network", Code(new SocketException((int)SocketError.ConnectionRefused)));
        Assert.Equal("db_timeout", Code(new TimeoutException()));
        Assert.Equal("db_timeout", Code(new OperationCanceledException()));
    }

    private sealed class Logs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Messages { get; } = new();
        public TaskCompletionSource<string> Failure { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> format)
        {
            var text = $"{format(state, error)} {error}";
            Messages.Enqueue((level, text));
            if (level == LogLevel.Warning && text.Contains("Database readiness failed"))
                Failure.TrySetResult(text);
        }
    }
}

public sealed class SlowReadinessTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task ConcurrentRequestsShareOneProbeAndReuseItsLateSuccess()
    {
        await using (var seed = database.CreateApp())
            seed.CreateClient().Dispose();

        var gate = new MigrationGate();
        await using var app = database.CreateApp(environment: "Production");
        await using var slow = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<LearningDb>(options => options.AddInterceptors(gate))));
        using var client = slow.CreateClient();
        var checks = Task.WhenAll(client.GetAsync("/health/ready"), client.GetAsync("/health/ready"));
        try
        {
            var responses = await checks.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode));
            Assert.Equal(1, gate.Calls);
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();
        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();
        Assert.Equal(1, gate.Calls);
    }

    private sealed class MigrationGate : DbCommandInterceptor
    {
        public int Calls;
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            await Resume.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
}
