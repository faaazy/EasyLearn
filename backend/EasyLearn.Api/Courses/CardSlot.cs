using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

// A manually saved card and a card derived from a mistake share a single logical identity.
internal sealed record CardSlot(Flashcard? Saved, LearnerError? Source, int Frequency)
{
    internal long? ActiveVersion => Saved is not null
        ? Saved.Archived ? null : Saved.Version
        : Frequency >= MistakeFrequency.AutomaticCardThreshold ? Source!.Version : null;

    // A batch must see a stable deck. Ordinary edits and reviews can still run on distinct cards in parallel.
    private static string DeckKey(LearningDb db, Guid courseId) => $"cards:{db.OwnerId}:{courseId}";

    internal static Task LockDeck(LearningDb db, Guid courseId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({DeckKey(db, courseId)}, 0))", ct);

    internal static async Task ExcludeAutomaticPairs(LearningDb db, Guid courseId,
        HashSet<(string Front, string Back)> pairs, CancellationToken ct)
    {
        if (pairs.Count == 0) return;
        // Only frequent mistakes without a saved override contribute a derived card.
        var cards = db.Flashcards.Where(c => c.CourseId == courseId);
        var mistakes = await db.LearnerErrors.AsNoTracking()
            .Where(e => e.CourseId == courseId && !e.Archived && !cards.Any(c => c.Id == e.Id))
            .ToArrayAsync(ct);
        var matching = mistakes.Where(e => pairs.Contains((e.Original, e.Correction))).ToArray();
        foreach (var (mistake, count) in await MistakeFrequency.Count(db, matching, ct))
            if (count >= MistakeFrequency.AutomaticCardThreshold)
                pairs.Remove((mistake.Original, mistake.Correction));
    }

    // Always invoked inside a transaction. Text edits and reviews must lock in the same order,
    // including the first time a derived card is edited or reviewed.
    internal static async Task<CardSlot> Lock(LearningDb db, Guid courseId, Guid id, CancellationToken ct)
    {
        var deck = DeckKey(db, courseId);
        var key = $"{deck}:{id}";
        await db.Database.ExecuteSqlAsync($"""
            SELECT pg_advisory_xact_lock_shared(hashtextextended({deck}, 0));
            SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));
            """, ct);
        var card = await db.Flashcards.SingleOrDefaultAsync(c => c.CourseId == courseId && c.Id == id, ct);
        var source = await db.LearnerErrors.FromSql($"""
            SELECT * FROM learning."LearnerErrors"
            WHERE "OwnerId" = {db.OwnerId} AND "CourseId" = {courseId} AND "Id" = {id} AND NOT "Archived"
            FOR UPDATE
            """).AsNoTracking().SingleOrDefaultAsync(ct);
        var frequency = source == null ? 0 : (await MistakeFrequency.Count(db, [source], ct))[source];
        return new(card, source, frequency);
    }
}
