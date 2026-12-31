using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using static EasyLearn.Api.Data.CourseEntry;
using static EasyLearn.Api.Data.Flashcard;

namespace EasyLearn.Api.Courses;

internal static class CardEndpoints
{
    private static readonly CourseEntries<Flashcard, CardEntry> Entries =
        new("cards", Describe, Conflict);

    internal sealed record CardEntry(Guid Id, string Front, string Back, string Context,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version, bool Archived);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateCard(Guid Id,
        [property: MaxLength(FrontLimit)] string Front,
        [property: MaxLength(BackLimit)] string Back,
        [property: MaxLength(ContextLimit)] string? Context = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record EditCard(
        [property: MaxLength(FrontLimit)] string Front,
        [property: MaxLength(BackLimit)] string Back,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version,
        [property: JsonRequired] bool Archived,
        [property: MaxLength(ContextLimit)] string? Context = null);

    internal static void MapCards(this RouteGroupBuilder api)
    {
        var cards = api.MapGroup("/courses/{courseId:guid}/cards").WithTags("Cards");
        cards.MapGet("", Entries.List).Produces<CardEntry[]>().ProducesProblem(404);
        cards.MapPost("", Create).Produces<CardEntry>(201)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        cards.MapPut("/{id:guid}", Update).Produces<CardEntry>()
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static CardEntry Describe(Flashcard item) =>
        new(item.Id, item.Front, item.Back, item.Context, item.Version, item.Archived);

    private static async Task<IResult> Create(Guid courseId, CreateCard request,
        LearningDb db, CancellationToken ct)
    {
        var text = Normalize(request.Front, request.Back, request.Context);
        if (text is null) return InvalidText();
        var entry = new Flashcard
        {
            CourseId = courseId, Id = request.Id, Front = text.Front, Back = text.Back, Context = text.Context
        };
        return await Entries.Create(entry, existing => existing.Front == text.Front &&
            existing.Back == text.Back && existing.Context == text.Context, db, ct);
    }

    private static async Task<IResult> Update(Guid courseId, Guid id, EditCard request,
        LearningDb db, CancellationToken ct)
    {
        var text = Normalize(request.Front, request.Back, request.Context);
        if (text is null) return InvalidText();
        return await Entries.Update(courseId, id, request.Version, request.Archived, item =>
        {
            item.Front = text.Front;
            item.Back = text.Back;
            item.Context = text.Context;
        }, db, ct);
    }

    private sealed record CardText(string Front, string Back, string Context);

    private static CardText? Normalize(string? front, string? back, string? context)
    {
        if (string.IsNullOrWhiteSpace(front) || front.Length > FrontLimit || front.Contains('\0') ||
            string.IsNullOrWhiteSpace(back) || back.Length > BackLimit || back.Contains('\0') ||
            context is { Length: > ContextLimit } || context?.Contains('\0') == true)
            return null;
        return new(front.Trim(), back.Trim(), context?.Trim() ?? "");
    }

    private static IResult InvalidText() => ApiError.Create(400,
        $"Введите вопрос до {FrontLimit} символов и ответ до {BackLimit}. Контекст — до {ContextLimit} символов.",
        $"Enter a prompt of up to {FrontLimit} characters and an answer of up to {BackLimit}. Context can be up to {ContextLimit} characters.");

    private static IResult Conflict() => ApiError.Create(409,
        "Карточка изменилась. Обновите список и повторите правку.",
        "This card has changed. Refresh the list and edit it again.");
}
