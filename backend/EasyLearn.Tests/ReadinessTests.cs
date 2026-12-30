using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using EasyLearn.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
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
    public async Task SilentPeerDoesNotHoldReadinessUntilTheDriverTimeout()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using var app = database.CreateApp(environment: "Production");
        await using var stalled = app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = $"Host=127.0.0.1;Port={port};Username=test;Database=test;" +
                    "SSL Mode=VerifyFull;GSS Encryption Mode=Disable;Pooling=false;Timeout=30"
            })));

        var check = AssertUnavailable(stalled, "db_timeout");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        await check.WaitAsync(TimeSpan.FromSeconds(8));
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
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> format) => Messages.Enqueue((level, $"{format(state, error)} {error}"));
    }
}
