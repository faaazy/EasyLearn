using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Conversations;

internal static class UsageJournal
{
    internal sealed record Entry(DateTimeOffset CreatedAt, string Model, string Operation, string Status,
        long DurationMs, int? InputTokens, int? OutputTokens, decimal? CostUsd);

    // Independent of the request transaction and cancellation. Never flush pending lesson changes.
    internal static Func<TrialUsage, Task> ForTrial(DbContextOptions<LearningDb> options, CurrentOwner owner, Guid conversationId)
    {
        return async usage =>
        {
            await using var journal = new LearningDb(options, owner);
            journal.AiUsageLogs.Add(new AiUsageLog(owner.Id, conversationId, usage));
            await journal.SaveChangesAsync();
        };
    }

    internal static async Task<IResult> Recent(Guid id, LearningDb db, CancellationToken ct)
    {
        if (!await db.Conversations.AnyAsync(c => c.Id == id, ct)) return Results.NotFound();
        var rows = await db.AiUsageLogs.AsNoTracking().Where(u => u.ConversationId == id)
            .OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Take(50)
            .Select(u => new Entry(u.CreatedAt, u.Model, u.Operation, u.Status.ToString(),
                u.DurationMs, u.InputTokens, u.OutputTokens, u.CostUsd)).ToArrayAsync(ct);
        return Results.Ok(rows);
    }
}
