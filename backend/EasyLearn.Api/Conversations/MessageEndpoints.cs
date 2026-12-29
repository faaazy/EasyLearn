using System.Diagnostics;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Conversations;

internal static class MessageEndpoints
{
    internal sealed record SendMessage(Guid ClientMessageId, [property: MaxLength(4000)] string Text);
    internal sealed record MessageView(Guid Id, string Role, string Text, Guid? ClientMessageId, DateTimeOffset CreatedAt);
    internal sealed record MessagePage(IEnumerable<MessageView> Items, string? NextBefore);

    internal static void MapMessages(this RouteGroupBuilder api)
    {
        api.MapGet("/conversations/{id:guid}/lesson-context", async (Guid id, LearningDb db, CancellationToken ct) =>
        {
            var context = await LessonContext.Read(id, db, ct);
            return context is null ? Results.NotFound() : Results.Ok(context);
        }).WithTags("Messages").Produces<LessonContext>().ProducesProblem(404);

        api.MapGet("/conversations/{id:guid}/usage", UsageJournal.Recent)
            .WithTags("Messages").Produces<UsageJournal.Entry[]>().ProducesProblem(404);

        var messages = api.MapGroup("/conversations/{id:guid}/messages").WithTags("Messages");
        messages.MapGet("", List).Produces<MessagePage>().ProducesProblem(400).ProducesProblem(404);
        messages.MapPost("", Send).Produces(204).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409).ProducesProblem(503);
    }

    private static async Task<IResult> List(Guid id, long? before, int? limit, LearningDb db, CancellationToken ct)
    {
        var count = limit ?? 40;
        if (count is < 1 or > 100 || before <= 0)
            return ApiError.Create(400, "Проверьте позицию и размер страницы (от 1 до 100).",
                "Check the cursor and page size (1 to 100).");

        if (!await db.Conversations.AnyAsync(c => c.Id == id, ct))
            return TypedResults.NotFound();

        var query = db.Messages.AsNoTracking().Where(m => m.ConversationId == id);
        if (before is not null)
            query = query.Where(m => m.Position < before);
        var page = await query.OrderByDescending(m => m.Position).Take(count + 1).ToListAsync(ct);
        var next = page.Count > count ? page[count - 1].Position.ToString(CultureInfo.InvariantCulture) : null;
        var items = page.Take(count).Reverse().Select(m =>
            new MessageView(m.Id, m.Role, m.Text, m.ClientMessageId, m.CreatedAt));
        return TypedResults.Ok(new MessagePage(items, next));
    }

    private static async Task<IResult> Send(Guid id, SendMessage request, LearningDb db,
        IAiGateway gateway, CancellationToken ct)
    {
        if (request.ClientMessageId == Guid.Empty || string.IsNullOrWhiteSpace(request.Text)
            || request.Text.Length > 4000 || request.Text.Contains('\0'))
            return ApiError.Create(400, "Укажите идентификатор и сообщение до 4000 символов.",
                "Provide a message ID and up to 4000 characters of text.");

        var attempt = Guid.Empty;
        try
        {
            LessonContext context;
            long position;
            long version;
            await using (var transaction = await db.Database.BeginTransactionAsync(ct))
            {
                // Serialize only writers to this branch. After the lock, a retry sees the committed pair.
                await db.LockConversationStateAsync(id, ct);
                var conversation = await db.Conversations.Include(c => c.State)
                    .SingleOrDefaultAsync(c => c.Id == id, ct);
                if (conversation is null)
                    return TypedResults.NotFound();

                var previous = await db.Messages.Where(m =>
                        m.ConversationId == id && m.ClientMessageId == request.ClientMessageId)
                    .Select(m => m.Text).SingleOrDefaultAsync(ct);
                if (previous is not null)
                    return previous == request.Text ? TypedResults.NoContent()
                        : ApiError.Create(409, "Этот идентификатор уже использован для другого сообщения.",
                            "This ID has already been used for a different message.");

                var snapshot = await LessonContext.Read(id, db, ct);
                if (snapshot is null) return TypedResults.NotFound();
                context = snapshot;
                var state = conversation.State;
                if (state.AttemptExpiresAt > DateTimeOffset.UtcNow) return Retry();
                position = state.LastPosition;

                // Only the deterministic local teacher can run inside this transaction.
                if (gateway is DemoGateway demo)
                {
                    var start = Stopwatch.GetTimestamp();
                    var reply = await demo.ContinueLesson(id, context, request.Text, position, ct);
                    var usage = new TrialUsage("local-demo", "ContinueLesson",
                        (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds, TrialStatus.Completed, 0, 0, 0m);
                    db.AiUsageLogs.Add(new AiUsageLog(db.OwnerId, id, usage));
                    state.AttemptId = null;
                    state.AttemptExpiresAt = null;
                    conversation.Append(request.Text, request.ClientMessageId);
                    conversation.Append(reply.Task!);
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return TypedResults.NoContent();
                }

                attempt = Guid.NewGuid();
                state.AttemptId = attempt;
                state.AttemptExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2);
                await db.SaveChangesAsync(ct);
                version = state.Version;
                await transaction.CommitAsync(ct);
            }

            db.ChangeTracker.Clear();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            TrialResult result;
            try
            {
                result = await gateway.ContinueLesson(id, context, request.Text, position, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Retry();
            }
            if (timeout.IsCancellationRequested || result is not { Status: TrialStatus.Completed, Task: { } task })
                return Retry();

            var saved = await SaveReply(db, id, request, attempt, version, context.MethodVersion, task, ct);
            if (saved is Microsoft.AspNetCore.Http.HttpResults.NoContent) attempt = Guid.Empty;
            return saved;
        }
        finally
        {
            // Release only our reservation, even when the caller disconnected.
            if (attempt != Guid.Empty)
                await db.ConversationStates.Where(s => s.ConversationId == id && s.AttemptId == attempt)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.AttemptId, (Guid?)null)
                        .SetProperty(s => s.AttemptExpiresAt, (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    private static async Task<IResult> SaveReply(LearningDb db, Guid id, SendMessage request,
        Guid attempt, long version, long methodVersion, string task, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockConversationStateAsync(id, ct);
        var conversation = await db.Conversations.Include(c => c.State)
            .SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is null) return TypedResults.NotFound();

        var state = conversation.State;
        if (state.AttemptId != attempt || state.AttemptExpiresAt <= DateTimeOffset.UtcNow) return Retry();
        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM learning."LearningProfiles"
            WHERE "OwnerId" = {db.OwnerId} AND "CourseId" = {conversation.CourseId} FOR SHARE
            """, ct);
        if (state.Version != version || !await db.LearningProfiles.AnyAsync(
            p => p.CourseId == conversation.CourseId && p.Version == methodVersion, ct))
            return ApiError.Create(409, "Урок изменился. Проверьте задание и отправьте ответ снова.",
                "The lesson changed. Check the task and send your answer again.");

        state.AttemptId = null;
        state.AttemptExpiresAt = null;
        conversation.Append(request.Text, request.ClientMessageId);
        conversation.Append(task);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static IResult Retry() => ApiError.Create(503,
        "Ответ временно недоступен. Повторите позже.", "Reply unavailable. Try again later.");
}
