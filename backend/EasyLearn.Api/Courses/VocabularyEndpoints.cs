using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using static EasyLearn.Api.Data.VocabularyItem;

namespace EasyLearn.Api.Courses;

internal static class VocabularyEndpoints
{
    internal sealed record VocabularyEntry(Guid Id, string Term, string Meaning, string Context,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version, bool Archived);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateVocabulary(Guid Id,
        [property: MaxLength(TermLimit)] string Term,
        [property: MaxLength(MeaningLimit)] string Meaning,
        [property: MaxLength(ContextLimit)] string? Context = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record EditVocabulary(
        [property: MaxLength(TermLimit)] string Term,
        [property: MaxLength(MeaningLimit)] string Meaning,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version,
        [property: JsonRequired] bool Archived,
        [property: MaxLength(ContextLimit)] string? Context = null);

    internal static void MapVocabulary(this RouteGroupBuilder api)
    {
        var vocabulary = api.MapGroup("/courses/{courseId:guid}/vocabulary").WithTags("Vocabulary");
        vocabulary.MapGet("", List).Produces<VocabularyEntry[]>().ProducesProblem(404);
        vocabulary.MapGet("/{id:guid}/examples", UsageExamples.List).Produces<string[]>().ProducesProblem(404);
        vocabulary.MapPost("", Create).Produces<VocabularyEntry>(201)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        vocabulary.MapPut("/{id:guid}", Update).Produces<VocabularyEntry>()
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static VocabularyEntry Describe(VocabularyItem item) =>
        new(item.Id, item.Term, item.Meaning, item.Context, item.Version, item.Archived);

    private static async Task<IResult> List(Guid courseId, LearningDb db, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        var entries = await db.VocabularyItems.AsNoTracking().Where(v => v.CourseId == courseId)
            .OrderByDescending(v => v.CreatedAt).ThenBy(v => v.Id).Select(v => Describe(v)).ToArrayAsync(ct);
        return TypedResults.Ok(entries);
    }

    private static async Task<IResult> Create(Guid courseId, CreateVocabulary request,
        LearningDb db, CancellationToken ct)
    {
        if (request.Id == Guid.Empty) return ApiError.ForStatus(400);
        var text = Normalize(request.Term, request.Meaning, request.Context);
        if (text is null) return InvalidText();
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Concurrent retries may arrive at different API instances before the first insert.
        var key = $"vocabulary:{db.OwnerId}:{courseId}:{request.Id}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        var item = await db.VocabularyItems.SingleOrDefaultAsync(
            v => v.CourseId == courseId && v.Id == request.Id, ct);
        if (item is null)
        {
            item = new VocabularyItem
            {
                OwnerId = db.OwnerId, CourseId = courseId, Id = request.Id,
                Term = text.Term, Meaning = text.Meaning, Context = text.Context
            };
            db.VocabularyItems.Add(item);
            await db.SaveChangesAsync(ct);
        }
        else if (item.Term != text.Term || item.Meaning != text.Meaning || item.Context != text.Context)
            return Conflict();

        await transaction.CommitAsync(ct);
        return TypedResults.Json(Describe(item), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> Update(Guid courseId, Guid id, EditVocabulary request,
        LearningDb db, CancellationToken ct)
    {
        if (id == Guid.Empty || request.Version < 1) return ApiError.ForStatus(400);
        var text = Normalize(request.Term, request.Meaning, request.Context);
        if (text is null) return InvalidText();

        var item = await db.VocabularyItems.SingleOrDefaultAsync(
            v => v.CourseId == courseId && v.Id == id, ct);
        if (item is null) return TypedResults.NotFound();
        if (item.Version != request.Version) return Conflict();

        item.Term = text.Term;
        item.Meaning = text.Meaning;
        item.Context = text.Context;
        item.Archived = request.Archived;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
        return TypedResults.Ok(Describe(item));
    }

    private sealed record EntryText(string Term, string Meaning, string Context);

    private static EntryText? Normalize(string? term, string? meaning, string? context)
    {
        if (string.IsNullOrWhiteSpace(term) || term.Length > TermLimit || term.Contains('\0') ||
            string.IsNullOrWhiteSpace(meaning) || meaning.Length > MeaningLimit || meaning.Contains('\0') ||
            context is { Length: > ContextLimit } || context?.Contains('\0') == true)
            return null;
        return new(term.Trim(), meaning.Trim(), context?.Trim() ?? "");
    }

    private static IResult InvalidText() => ApiError.Create(400,
        $"Введите слово или фразу до {TermLimit} символов и значение до {MeaningLimit}. Контекст — до {ContextLimit} символов.",
        $"Enter a word or phrase of up to {TermLimit} characters and a meaning of up to {MeaningLimit}. Context can be up to {ContextLimit} characters.");

    private static IResult Conflict() => ApiError.Create(409,
        "Запись в словаре изменилась. Обновите словарь и повторите правку.",
        "This entry has changed. Refresh the vocabulary list and edit it again.");
}
