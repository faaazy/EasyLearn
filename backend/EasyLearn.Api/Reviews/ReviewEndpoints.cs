using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Courses;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Reviews;

internal static class ReviewEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record RateCard(Guid EventId,
        [property: Range(1, 4), JsonNumberHandling(JsonNumberHandling.Strict)] int Rating,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long CardVersion,
        [property: JsonRequired, JsonNumberHandling(JsonNumberHandling.Strict)] long ReviewVersion);

    internal sealed record ReviewResult(DateTimeOffset DueAt,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long ReviewVersion, string Algorithm);

    internal static void MapReviews(this RouteGroupBuilder api)
    {
        api.MapPost("/courses/{courseId:guid}/cards/{id:guid}/reviews", Rate)
            .WithTags("Cards").Produces<ReviewResult>()
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<IResult> Rate(Guid courseId, Guid id, RateCard request,
        LearningDb db, TimeProvider clock, IReviewScheduler scheduler, CancellationToken ct)
    {
        if (id == Guid.Empty || request.EventId == Guid.Empty || request.Rating is < 1 or > 4 ||
            request.CardVersion < 1 || request.ReviewVersion < 0)
            return ApiError.ForStatus(400);

        // Serialize by event before the card lock, so the same id cannot rate two different cards.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var key = $"review:{db.OwnerId}:{request.EventId}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        var previous = await db.ReviewLogs.AsNoTracking().SingleOrDefaultAsync(l => l.EventId == request.EventId, ct);
        if (previous != null)
        {
            if (previous.CourseId != courseId || previous.CardId != id || previous.Rating != request.Rating ||
                previous.CardVersion != request.CardVersion || previous.ReviewVersion - 1 != request.ReviewVersion)
                return Conflict();
            return Result(previous);
        }

        var slot = await CardSlot.Lock(db, courseId, id, ct);
        if (slot.ActiveVersion is not long version) return TypedResults.NotFound();
        if (version != request.CardVersion) return Conflict();

        var state = await db.ReviewStates.SingleOrDefaultAsync(s => s.CourseId == courseId && s.CardId == id, ct);
        if ((state?.Version ?? 0) != request.ReviewVersion) return Conflict();

        var now = ToDatabaseTime(clock.GetUtcNow());
        var next = scheduler.Schedule(state?.StateJson, request.Rating, now);
        if (state == null)
        {
            state = new ReviewState { OwnerId = db.OwnerId, CourseId = courseId, CardId = id };
            db.ReviewStates.Add(state);
        }
        else
        {
            // Every accepted rating advances Version, even if a scheduler yields an identical snapshot.
            db.Entry(state).Property(s => s.StateJson).IsModified = true;
        }

        state.StateJson = next.StateJson;
        state.DueAt = ToDatabaseTime(next.DueAt);
        state.Algorithm = next.Algorithm;
        var log = new ReviewLog
        {
            OwnerId = db.OwnerId, EventId = request.EventId, CourseId = courseId, CardId = id,
            CardVersion = version, ReviewVersion = request.ReviewVersion + 1, Rating = request.Rating,
            ReviewedAt = now, DueAt = state.DueAt, Algorithm = state.Algorithm
        };
        db.ReviewLogs.Add(log);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(log);
    }

    // PostgreSQL discards sub-microsecond ticks. The first response and every replay must agree.
    private static DateTimeOffset ToDatabaseTime(DateTimeOffset instant) =>
        new(instant.UtcTicks - instant.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    private static IResult Result(ReviewLog log) =>
        TypedResults.Ok(new ReviewResult(log.DueAt, log.ReviewVersion, log.Algorithm));

    private static IResult Conflict() => ApiError.Create(409,
        "Карточка или её расписание изменились. Обновите список перед повторением.",
        "The card or its schedule has changed. Refresh the list before reviewing.");
}
