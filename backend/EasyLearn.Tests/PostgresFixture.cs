using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace EasyLearn.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    // Both SQL identifiers come exclusively from this generated name, never from configuration.
    private readonly string database = $"easylearn_test_{Guid.NewGuid():N}";
    private readonly string server = Environment.GetEnvironmentVariable("EASYLEARN_TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5433;Username=learner;Password=local-only";
    private bool created;

    private string ConnectionString(string name) =>
        new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres"));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task InitializeAsync()
    {
        await ExecuteAsync($"CREATE DATABASE {database}");
        created = true;
    }

    public async Task DisposeAsync()
    {
        if (created)
            await ExecuteAsync($"DROP DATABASE {database}");
    }

    public WebApplicationFactory<Program> CreateApp(Guid? owner = null, string environment = "Development") =>
        new TestApi(ConnectionString(database), owner ?? Guid.NewGuid(), environment);

    public WebApplicationFactory<Program> CreateAppWithMissingDatabase() =>
        new TestApi(ConnectionString($"{database}_missing"), Guid.Empty, "Production");

    private sealed class TestApi(string connection, Guid owner, string environment)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = connection,
                    ["DevelopmentOwnerId"] = owner.ToString(),
                }));
        }
    }
}
