using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class CardBatchEndpoints
{
    private const int BatchLimit = 50;

    internal sealed record Candidate(Guid Id, [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version,
        string Front, string Back, string Context);

    internal sealed record BatchSummary(Guid Id, DateTimeOffset CreatedAt,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Count, DateTimeOffset? UndoneAt,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] int ArchivedCount, string[] Fronts);

    internal sealed record BatchList(Candidate[] Candidates, BatchSummary[] Batches);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Selection(Guid Id, [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateBatch(Guid Id, [property: MinLength(1), MaxLength(BatchLimit)] Selection[] Items);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record UndoBatch;

    internal static void MapBatches(this RouteGroupBuilder cards)
    {
        var batches = cards.MapGroup("/batches");
        batches.MapGet("", List).Produces<BatchList>().ProducesProblem(404);
        batches.MapPost("", Create).Produces<BatchSummary>(201)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        batches.MapPost("/{batchId:guid}/undo", Undo).Produces<BatchSummary>()
            .ProducesProblem(400).ProducesProblem(404);
    }

    private static async Task<IResult> List(Guid courseId, LearningDb db, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        return TypedResults.Ok(new BatchList(await Candidates(db, courseId, ct),
            await Summaries(db, courseId).ToArrayAsync(ct)));
    }

    private static IQueryable<BatchSummary> Summaries(LearningDb db, Guid courseId, Guid? id = null) =>
        db.CardBatches.Where(b => b.CourseId == courseId && (id == null || b.Id == id))
            .OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id)
            .Select(b => new BatchSummary(b.Id, b.CreatedAt, b.Items.Count, b.UndoneAt, b.ArchivedCount,
                b.Items.OrderBy(i => i.CardId).Select(i => i.Card.Front).ToArray()));

    private static async Task<Candidate[]> Candidates(LearningDb db, Guid courseId, CancellationToken ct)
    {
        // Archived cards still occupy their question/answer pair. An edited card retains its source.
        var cards = db.Flashcards.Where(c => c.CourseId == courseId);
        var words = await db.VocabularyItems
            .Where(v => v.CourseId == courseId && !v.Archived &&
                !db.CardBatchItems.Any(i => i.CourseId == courseId && i.VocabularyId == v.Id) &&
                !cards.Any(c => c.Front == v.Meaning && c.Back == v.Term))
            .OrderByDescending(v => v.CreatedAt).ThenBy(v => v.Id)
            .Select(v => new Candidate(v.Id, v.Version, v.Meaning, v.Term, v.Context))
            .ToArrayAsync(ct);
        if (words.Length == 0) return [];

        // Only frequent mistakes without a saved override contribute a derived card.
        var pairs = words.Select(w => (w.Front, w.Back)).ToHashSet();
        var mistakes = await db.LearnerErrors.AsNoTracking()
            .Where(e => e.CourseId == courseId && !e.Archived && !cards.Any(c => c.Id == e.Id))
            .ToArrayAsync(ct);
        var matching = mistakes.Where(e => pairs.Contains((e.Original, e.Correction))).ToArray();
        foreach (var (mistake, count) in await MistakeFrequency.Count(db, matching, ct))
            if (count >= MistakeFrequency.AutomaticCardThreshold)
                pairs.Remove((mistake.Original, mistake.Correction));

        // Keep only the newest vocabulary entry for each remaining pair.
        return words.Where(w => pairs.Remove((w.Front, w.Back))).ToArray();
    }

    private static async Task<IResult> Create(Guid courseId, CreateBatch request, LearningDb db, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.Items is not { Length: >= 1 and <= BatchLimit } ||
            request.Items.Any(i => i == null || i.Id == Guid.Empty || i.Version < 1) ||
            request.Items.DistinctBy(i => i.Id).Count() != request.Items.Length)
            return ApiError.Create(400, $"Выберите от 1 до {BatchLimit} разных записей словаря.",
                $"Select 1 to {BatchLimit} distinct vocabulary entries.");
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CardSlot.LockDeck(db, courseId, ct);
        var previous = await db.CardBatchItems
            .Where(i => i.CourseId == courseId && i.BatchId == request.Id)
            .Select(i => new Selection(i.VocabularyId, i.VocabularyVersion)).ToArrayAsync(ct);
        if (previous.Length > 0)
        {
            if (!previous.ToHashSet().SetEquals(request.Items)) return Conflict();
        }
        else
        {
            var ids = request.Items.Select(i => i.Id).ToArray();
            await db.Database.ExecuteSqlAsync($"""
                SELECT 1 FROM learning."VocabularyItems"
                WHERE "OwnerId" = {db.OwnerId} AND "CourseId" = {courseId} AND "Id" = ANY({ids})
                FOR SHARE
                """, ct);
            var candidates = (await Candidates(db, courseId, ct)).ToDictionary(c => c.Id);
            var batch = new CardBatch { OwnerId = db.OwnerId, CourseId = courseId, Id = request.Id };
            foreach (var item in request.Items)
            {
                if (!candidates.TryGetValue(item.Id, out var word) || word.Version != item.Version)
                    return Conflict();
                batch.Items.Add(new CardBatchItem
                {
                    OwnerId = db.OwnerId, CourseId = courseId, BatchId = batch.Id,
                    VocabularyId = word.Id, VocabularyVersion = word.Version,
                    Card = new Flashcard
                    {
                        OwnerId = db.OwnerId, CourseId = courseId, Id = Guid.NewGuid(),
                        Front = word.Front, Back = word.Back, Context = word.Context
                    }
                });
            }
            db.CardBatches.Add(batch);
            await db.SaveChangesAsync(ct);
        }

        var result = await Summaries(db, courseId, request.Id).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Json(result, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> Undo(Guid courseId, Guid batchId, UndoBatch request,
        LearningDb db, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CardSlot.LockDeck(db, courseId, ct);
        var batch = await db.CardBatches.Include(b => b.Items).ThenInclude(i => i.Card)
            .SingleOrDefaultAsync(b => b.CourseId == courseId && b.Id == batchId, ct);
        if (batch == null) return TypedResults.NotFound();

        if (batch.UndoneAt == null)
        {
            foreach (var item in batch.Items)
            {
                if (item.Card.Archived || item.Card.Version != 1) continue;
                item.Card.Archived = true;
                batch.ArchivedCount++;
            }
            batch.UndoneAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var result = await Summaries(db, courseId, batchId).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok(result);
    }

    private static IResult Conflict() => ApiError.Create(409,
        "Состав пакета изменился. Обновите список и выберите записи заново.",
        "The batch selection has changed. Refresh the list and select entries again.");
}
