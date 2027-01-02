using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using static EasyLearn.Api.Data.CourseEntry;
using static EasyLearn.Api.Data.LearnerError;

namespace EasyLearn.Api.Courses;

internal static class MistakeEndpoints
{
    private static readonly CourseEntries<LearnerError, MistakeEntry> Entries =
        new("mistakes", DescribeSaved, Conflict);

    internal sealed record MistakeEntry(Guid Id, string Original, string Correction, string Explanation,
        string Context, [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version, bool Archived,
        [property: JsonNumberHandling(JsonNumberHandling.Strict), Range(1, int.MaxValue)] int Occurrences);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateMistake(Guid Id,
        [property: MaxLength(ExampleLimit)] string Original,
        [property: MaxLength(ExampleLimit)] string Correction,
        [property: MaxLength(ExplanationLimit)] string? Explanation = null,
        [property: MaxLength(ContextLimit)] string? Context = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record EditMistake(
        [property: MaxLength(ExampleLimit)] string Original,
        [property: MaxLength(ExampleLimit)] string Correction,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version,
        [property: JsonRequired] bool Archived,
        [property: MaxLength(ExplanationLimit)] string? Explanation = null,
        [property: MaxLength(ContextLimit)] string? Context = null);

    internal static void MapMistakes(this RouteGroupBuilder api)
    {
        var mistakes = api.MapGroup("/courses/{courseId:guid}/mistakes").WithTags("Mistakes");
        mistakes.MapGet("", List).Produces<MistakeEntry[]>().ProducesProblem(404);
        mistakes.MapPost("", Create).Produces<MistakeEntry>(201)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        mistakes.MapPut("/{id:guid}", Update).Produces<MistakeEntry>()
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<IResult> List(Guid courseId, LearningDb db, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        var errors = await db.LearnerErrors.AsNoTracking().Where(e => e.CourseId == courseId).ToArrayAsync(ct);
        var counts = await MistakeFrequency.Count(db, errors, ct);
        return TypedResults.Ok(errors.OrderByDescending(e => counts[e]).ThenByDescending(e => e.CreatedAt)
            .ThenBy(e => e.Id).Select(e => Describe(e, counts[e])).ToArray());
    }

    private static async Task<MistakeEntry> DescribeSaved(LearnerError item, LearningDb db, CancellationToken ct)
    {
        var counts = await MistakeFrequency.Count(db, [item], ct);
        return Describe(item, counts[item]);
    }

    private static MistakeEntry Describe(LearnerError item, int occurrences) =>
        new(item.Id, item.Original, item.Correction, item.Explanation, item.Context,
            item.Version, item.Archived, occurrences);

    private static async Task<IResult> Create(Guid courseId, CreateMistake request,
        LearningDb db, CancellationToken ct)
    {
        var text = Normalize(request.Original, request.Correction, request.Explanation, request.Context);
        if (text is null) return InvalidText();
        if (CardTopics.ForCard(request.Id) != null) return ApiError.ForStatus(400);
        var entry = new LearnerError
        {
            CourseId = courseId, Id = request.Id, Original = text.Original, Correction = text.Correction,
            Explanation = text.Explanation, Context = text.Context
        };
        return await Entries.Create(entry, existing => existing.Original == text.Original &&
            existing.Correction == text.Correction && existing.Explanation == text.Explanation &&
            existing.Context == text.Context, db, ct);
    }

    private static async Task<IResult> Update(Guid courseId, Guid id, EditMistake request,
        LearningDb db, CancellationToken ct)
    {
        var text = Normalize(request.Original, request.Correction, request.Explanation, request.Context);
        if (text is null) return InvalidText();
        return await Entries.Update(courseId, id, request.Version, request.Archived, item =>
        {
            item.Original = text.Original;
            item.Correction = text.Correction;
            item.Explanation = text.Explanation;
            item.Context = text.Context;
        }, db, ct);
    }

    private sealed record MistakeText(string Original, string Correction, string Explanation, string Context);

    private static MistakeText? Normalize(string? original, string? correction, string? explanation, string? context)
    {
        if (string.IsNullOrWhiteSpace(original) || original.Length > ExampleLimit || original.Contains('\0') ||
            string.IsNullOrWhiteSpace(correction) || correction.Length > ExampleLimit || correction.Contains('\0') ||
            explanation is { Length: > ExplanationLimit } || explanation?.Contains('\0') == true ||
            context is { Length: > ContextLimit } || context?.Contains('\0') == true)
            return null;
        original = original.Trim();
        correction = correction.Trim();
        if (original == correction) return null;
        return new(original, correction, explanation?.Trim() ?? "", context?.Trim() ?? "");
    }

    private static IResult InvalidText() => ApiError.Create(400,
        $"Введите разные исходный и исправленный варианты до {ExampleLimit} символов каждый. Пояснение и контекст — до {ExplanationLimit} символов каждый.",
        $"Enter different original and corrected versions of up to {ExampleLimit} characters each. The explanation and context can each be up to {ExplanationLimit} characters.");

    private static IResult Conflict() => ApiError.Create(409,
        "Запись об ошибке изменилась. Обновите список и повторите правку.",
        "This mistake has changed. Refresh the list and edit it again.");
}
