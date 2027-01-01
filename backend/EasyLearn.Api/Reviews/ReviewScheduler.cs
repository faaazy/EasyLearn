using System.Text.Json;
using FsrsSharp.Configuration;
using FsrsSharp.Core;
using FsrsSharp.Models;

namespace EasyLearn.Api.Reviews;

internal sealed record ScheduledReview(string StateJson, DateTimeOffset DueAt, string Algorithm);

internal interface IReviewScheduler
{
    ScheduledReview Schedule(string? stateJson, int rating, DateTimeOffset now);
}

internal sealed class ReviewScheduler : IReviewScheduler
{
    private readonly Scheduler scheduler = new(new FsrsConfig { EnableFuzzing = false });

    // Keep storage independent of the library's constructor and its optional argument types.
    private sealed record Snapshot(Guid CardId, State State, int? Step, double? Stability, double? Difficulty,
        DateTimeOffset Due, DateTimeOffset? LastReview)
    {
        public Card Restore() => new(CardId, State, Step, Stability, Difficulty, Due, LastReview);
    }

    public ScheduledReview Schedule(string? stateJson, int rating, DateTimeOffset now)
    {
        if (rating is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(rating));
        var card = stateJson == null ? new Card() :
            (JsonSerializer.Deserialize<Snapshot>(stateJson) ?? throw new JsonException()).Restore();
        var next = scheduler.ReviewCard(card, (Rating)rating, now.ToUniversalTime()).Card;
        var state = new Snapshot(next.CardId, next.State, next.Step, next.Stability, next.Difficulty,
            next.Due, next.LastReview);
        return new(JsonSerializer.Serialize(state), next.Due, "FSRS-6/Fsrs.Sharp-2.0.0");
    }
}
