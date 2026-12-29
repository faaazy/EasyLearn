using System.Net.Http.Json;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EasyLearn.Tests;

public sealed class AiUsageLogTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private static Task<Guid> Lesson(LearningDb db) =>
        db.Conversations.Where(c => c.Kind == "lesson").Select(c => c.Id).SingleAsync();

    [Fact]
    public async Task UsageCannotBeReadOrRecordedAcrossOwners()
    {
        await using var app = database.CreateApp();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var id = await Lesson(db);
        var usage = new TrialUsage("test", "ContinueLesson", 0, TrialStatus.Blocked, 0, 0, 0m);
        db.AiUsageLogs.Add(new(db.OwnerId, id, usage));
        await db.SaveChangesAsync();
        Assert.True(await db.AiUsageLogs.AnyAsync());

        await using var other = database.CreateApp();
        await using var otherScope = other.Services.CreateAsyncScope();
        var stranger = otherScope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.False(await stranger.AiUsageLogs.AnyAsync());
        stranger.AiUsageLogs.Add(new(stranger.OwnerId, id, usage));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => stranger.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
    }

    [Fact]
    public async Task UnknownZeroAndFractionalUsageRoundTripSeparately()
    {
        await using var app = database.CreateApp();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var id = await Lesson(db);
        TrialUsage[] attempts =
        [
            new("test", "ContinueLesson", 0, TrialStatus.Blocked, 0, 0, 0m),
            new("test", "ContinueLesson", 4, TrialStatus.RetryLater, null, null, null),
            new("backup", "ContinueLesson", 8, TrialStatus.Completed, 12, 3, 0.0000000123456789m)
        ];
        foreach (var attempt in attempts)
            db.AiUsageLogs.Add(new(db.OwnerId, id, attempt));
        await db.SaveChangesAsync();

        var saved = await db.AiUsageLogs.OrderBy(u => u.DurationMs).Select(u =>
            new TrialUsage(u.Model, u.Operation, u.DurationMs, u.Status, u.InputTokens, u.OutputTokens, u.CostUsd))
            .ToArrayAsync();
        Assert.Equal(attempts, saved);
    }

    [Fact]
    public async Task DemoLogsEachNewMessageOnceWithoutLessonText()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var id = await Lesson(db);
        var path = $"/api/conversations/{id}/messages";
        var send = new { clientMessageId = Guid.NewGuid(), text = "PRIVATE_ANSWER" };
        (await client.PostAsJsonAsync(path, send)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(path, send)).EnsureSuccessStatusCode();
        var first = await db.AiUsageLogs.SingleAsync();
        Assert.Equal(id, first.ConversationId);
        Assert.Equal("local-demo", first.Model);
        Assert.Equal("ContinueLesson", first.Operation);
        Assert.Equal(TrialStatus.Completed, first.Status);
        Assert.Equal(0, first.InputTokens);
        Assert.Equal(0, first.OutputTokens);
        Assert.Equal(0m, first.CostUsd);

        var row = await db.Database.SqlQuery<string>($"""
            SELECT row_to_json(u)::text AS "Value" FROM learning."AiUsageLogs" u WHERE u."OwnerId" = {db.OwnerId}
            """).SingleAsync();
        Assert.DoesNotContain(send.text, row);
        Assert.DoesNotContain(await db.LearningProfiles.Select(p => p.Method).SingleAsync(), row);
        Assert.DoesNotContain((await db.ConversationStates.SingleAsync(s => s.ConversationId == id)).LastTask!, row);

        (await client.PostAsJsonAsync(path, send with { clientMessageId = Guid.NewGuid() })).EnsureSuccessStatusCode();
        Assert.Equal(2, await db.AiUsageLogs.CountAsync());
    }
}
