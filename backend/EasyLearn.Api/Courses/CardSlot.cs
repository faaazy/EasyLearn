using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

// A manually saved card and a card derived from a mistake share a single logical identity.
internal sealed record CardSlot(Flashcard? Saved, LearnerError? Source, int Frequency)
{
    internal long? ActiveVersion => Saved is not null
        ? Saved.Archived ? null : Saved.Version
        : Frequency >= MistakeFrequency.AutomaticCardThreshold ? Source!.Version : null;

    // Always invoked inside a transaction. Text edits and reviews must lock in the same order,
    // including the first time a derived card is edited or reviewed.
    internal static async Task<CardSlot> Lock(LearningDb db, Guid courseId, Guid id, CancellationToken ct)
    {
        var key = $"cards:{db.OwnerId}:{courseId}:{id}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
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
