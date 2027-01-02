using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using static EasyLearn.Api.Data.CourseEntry;
using static EasyLearn.Api.Data.Flashcard;

namespace EasyLearn.Api.Courses;

internal static class CardEndpoints
{
    internal sealed record CardEntry(Guid Id, string Front, string Back, string Context,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version, bool Archived, Guid CourseId,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Occurrences,
        DateTimeOffset? DueAt = null,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long ReviewVersion = 0,
        string Source = "manual", string? TopicId = null, string? TopicTitleRu = null, string? TopicTitleEn = null);

    internal sealed record PreviousText([property: JsonNumberHandling(JsonNumberHandling.Strict)] long Version,
        string Front, string Back, string Context, DateTimeOffset ReplacedAt);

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
        api.MapGet("/cards", AllCards).WithTags("Cards").Produces<CardEntry[]>();
        var cards = api.MapGroup("/courses/{courseId:guid}/cards").WithTags("Cards");
        cards.MapBatches();
        cards.MapTopics();
        cards.MapGet("", CourseCards).Produces<CardEntry[]>().ProducesProblem(404);
        cards.MapGet("/{id:guid}/history", History).Produces<PreviousText[]>()
            .ProducesProblem(400).ProducesProblem(404);
        cards.MapPost("", Create).Produces<CardEntry>(201)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        cards.MapPut("/{id:guid}", Update).Produces<CardEntry>()
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<IResult> CourseCards(Guid courseId, LearningDb db, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        return await List(courseId, db, ct);
    }

    private static Task<IResult> AllCards(LearningDb db, CancellationToken ct) => List(null, db, ct);

    private static async Task<IResult> History(Guid courseId, Guid id, long? before, int? limit,
        LearningDb db, CancellationToken ct)
    {
        var count = limit ?? 20;
        if (count is < 1 or > 100 || before <= 0)
            return ApiError.Create(400, "Проверьте номер версии и размер страницы (от 1 до 100).",
                "Check the version number and page size (1 to 100).");

        if (!await db.Flashcards.AnyAsync(c => c.CourseId == courseId && c.Id == id, ct))
        {
            // Until the first edit, only a frequent, active mistake represents a card.
            var source = await db.LearnerErrors.AsNoTracking().SingleOrDefaultAsync(
                e => e.CourseId == courseId && e.Id == id && !e.Archived, ct);
            if (source == null) return TypedResults.NotFound();
            var counts = await MistakeFrequency.Count(db, [source], ct);
            if (counts[source] < MistakeFrequency.AutomaticCardThreshold) return TypedResults.NotFound();
            return TypedResults.Ok(Array.Empty<PreviousText>());
        }

        var page = await db.CardRevisions
            .Where(r => r.CourseId == courseId && r.CardId == id && (before == null || r.Version < before))
            .OrderByDescending(r => r.Version).Take(count)
            .Select(r => new PreviousText(r.Version, r.Front, r.Back, r.Context, r.CreatedAt))
            .ToArrayAsync(ct);
        return TypedResults.Ok(page);
    }

    private static async Task<IResult> List(Guid? courseId, LearningDb db, CancellationToken ct)
    {
        var mistakes = await db.LearnerErrors.AsNoTracking()
            .Where(e => !e.Archived && (courseId == null || e.CourseId == courseId)).ToArrayAsync(ct);
        var counts = await MistakeFrequency.Count(db, mistakes, ct);
        var sources = mistakes.ToDictionary(e => (e.CourseId, e.Id));
        // Include archived cards until after merging. An archived override must still suppress its source.
        var saved = await SavedCards(db, courseId).ToArrayAsync(ct);
        var deck = new List<(CardEntry Card, DateTimeOffset CreatedAt)>();
        foreach (var row in saved)
        {
            var item = row.Card;
            var linked = sources.Remove((item.CourseId, item.Id), out var source);
            if (courseId != null || !item.Archived)
                deck.Add((Describe(row, linked ? counts[source!] : 0), item.CreatedAt));
        }
        foreach (var source in sources.Values)
        {
            if (counts[source] < MistakeFrequency.AutomaticCardThreshold) continue;
            var text = DerivedText(source);
            var card = new CardEntry(source.Id, text.Front, text.Back, text.Context,
                source.Version, false, source.CourseId, counts[source], Source: "mistake");
            deck.Add((card, source.CreatedAt));
        }

        var reviews = await Schedules(db, courseId)
            .ToDictionaryAsync(s => (s.CourseId, s.CardId), ct);
        return TypedResults.Ok(deck.OrderByDescending(row => row.Card.Occurrences)
            .ThenByDescending(row => row.CreatedAt).ThenBy(row => row.Card.CourseId).ThenBy(row => row.Card.Id)
            .Select(row => WithSchedule(row.Card, reviews.GetValueOrDefault((row.Card.CourseId, row.Card.Id))))
            .ToArray());
    }

    private sealed record Schedule
    {
        public Guid CourseId { get; init; }
        public Guid CardId { get; init; }
        public DateTimeOffset DueAt { get; init; }
        public long Version { get; init; }
    }

    private static IQueryable<Schedule> Schedules(LearningDb db, Guid? courseId) =>
        db.ReviewStates.Where(s => courseId == null || s.CourseId == courseId)
            .Select(s => new Schedule { CourseId = s.CourseId, CardId = s.CardId, DueAt = s.DueAt, Version = s.Version });

    private static CardEntry WithSchedule(CardEntry card, Schedule? schedule) =>
        schedule is null ? card : card with { DueAt = schedule.DueAt, ReviewVersion = schedule.Version };

    private sealed record SavedCard(Flashcard Card, bool FromVocabulary, bool FromMistake);

    private static IQueryable<SavedCard> SavedCards(LearningDb db, Guid? courseId, Guid? cardId = null) =>
        db.Flashcards.AsNoTracking()
            .Where(c => (courseId == null || c.CourseId == courseId) && (cardId == null || c.Id == cardId))
            .Select(c => new SavedCard(c,
                db.CardBatchItems.Any(i => i.CourseId == c.CourseId && i.CardId == c.Id),
                db.LearnerErrors.Any(e => e.CourseId == c.CourseId && e.Id == c.Id)));

    private static CardEntry Describe(SavedCard row, int occurrences)
    {
        var item = row.Card;
        var topic = CardTopics.ForCard(item.Id);
        var source = topic != null ? "topic" : row.FromVocabulary ? "vocabulary" : row.FromMistake ? "mistake" : "manual";
        return new(item.Id, item.Front, item.Back, item.Context, item.Version, item.Archived, item.CourseId,
            occurrences, Source: source, TopicId: topic?.Id, TopicTitleRu: topic?.TitleRu, TopicTitleEn: topic?.TitleEn);
    }

    private static Task<IResult> Create(Guid courseId, CreateCard request, LearningDb db, CancellationToken ct) =>
        Save(courseId, request.Id, null, false, Normalize(request.Front, request.Back, request.Context), db, ct);

    private static Task<IResult> Update(Guid courseId, Guid id, EditCard request, LearningDb db, CancellationToken ct) =>
        Save(courseId, id, request.Version, request.Archived,
            Normalize(request.Front, request.Back, request.Context), db, ct);

    private static async Task<IResult> Save(Guid courseId, Guid id, long? version, bool archived,
        CardText? text, LearningDb db, CancellationToken ct)
    {
        if (text is null) return InvalidText();
        if (id == Guid.Empty || version < 1 || (version == null && CardTopics.ForCard(id) != null))
            return ApiError.ForStatus(400);
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        // Both POST and the first edit of an automatic card can insert into the same slot.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (card, source, frequency) = await CardSlot.Lock(db, courseId, id, ct);
        CardText? previous = card == null ? null : new(card.Front, card.Back, card.Context);

        if (card == null)
        {
            var derived = frequency >= MistakeFrequency.AutomaticCardThreshold;
            if (version != null && !derived) return TypedResults.NotFound();
            if (derived && version != source!.Version) return Conflict();
            if (derived) previous = DerivedText(source!);

            card = new Flashcard
            {
                OwnerId = db.OwnerId, CourseId = courseId, Id = id, Front = text.Front, Back = text.Back,
                Context = text.Context, Archived = archived, Version = (version ?? 0) + 1
            };
            db.Flashcards.Add(card);
        }
        else if (version == null)
        {
            if (previous != text) return Conflict();
        }
        else
        {
            if (card.Version != version) return Conflict();
            card.Front = text.Front;
            card.Back = text.Back;
            card.Context = text.Context;
            card.Archived = archived;
        }

        if (version is long priorVersion && previous != null && previous != text)
            db.CardRevisions.Add(new CardRevision
            {
                OwnerId = db.OwnerId, CourseId = courseId, CardId = id, Version = priorVersion,
                Front = previous.Front, Back = previous.Back, Context = previous.Context
            });

        await db.SaveChangesAsync(ct);
        var schedule = await Schedules(db, courseId).SingleOrDefaultAsync(s => s.CardId == id, ct);
        var saved = await SavedCards(db, courseId, id).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Json(WithSchedule(Describe(saved, frequency), schedule),
            statusCode: version == null ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    private sealed record CardText(string Front, string Back, string Context);

    private static CardText DerivedText(LearnerError source) =>
        new(source.Original, source.Correction, source.Context.Length == 0 ? source.Explanation : source.Context);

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
