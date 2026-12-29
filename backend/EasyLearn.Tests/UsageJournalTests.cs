using System.Net;
using System.Net.Http.Json;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace EasyLearn.Tests;

public sealed class UsageJournalTests(PostgresFixture database, ITestOutputHelper output) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task FallbackAttemptsSurviveRestartAndRemainPrivate()
    {
        var owner = Guid.NewGuid();
        Guid lesson;
        Guid grammar;
        await using (var app = database.CreateApp(owner))
        {
            await using var scope = app.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<LearningDb>();
            lesson = await db.Conversations.Where(c => c.Kind == "lesson").Select(c => c.Id).SingleAsync();
            grammar = await db.Conversations.Where(c => c.Kind == "grammar").Select(c => c.Id).SingleAsync();
            var save = UsageJournal.ForTrial(services.GetRequiredService<DbContextOptions<LearningDb>>(),
                services.GetRequiredService<CurrentOwner>(), lesson);
            var context = await LessonContext.Read(lesson, db, default);
            var trial = new ProviderTrial(context!, new(100, 25, (_, _) => 75), save, (route, _, _) =>
            {
                if (route.Model == "test-primary") throw new TimeoutException("private-error");
                return Task.FromResult(new TrialResponse("""{"Task":"private-task"}""", 72, 9, 0m));
            });
            var first = new ProviderRoute("test-primary", true, true, "private", 0m);
            var result = await trial.Run(first, first with { Model = "test-backup" }, "private-input", default, true);
            Assert.Equal(TrialStatus.Completed, result.Status);
        }

        await using var restarted = database.CreateApp(owner);
        using var client = restarted.CreateClient();
        var url = $"/api/conversations/{lesson}/usage";
        var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private", json);
        output.WriteLine(json);
        var rows = await response.Content.ReadFromJsonAsync<UsageJournal.Entry[]>();
        Assert.Equal(2, rows!.Length);
        Assert.Equal("Completed", rows[0].Status);
        Assert.Equal(72, rows[0].InputTokens);
        Assert.Equal(9, rows[0].OutputTokens);
        Assert.Equal(0m, rows[0].CostUsd);
        Assert.Equal("RetryLater", rows[1].Status);
        Assert.Null(rows[1].CostUsd);
        Assert.Empty((await client.GetFromJsonAsync<UsageJournal.Entry[]>($"/api/conversations/{grammar}/usage"))!);
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
    }
}
