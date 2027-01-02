using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class CardTopicEndpoints
{
    internal sealed record TopicSummary(string Id, string TitleRu, string TitleEn, int Count, bool Started);
    internal sealed record TopicResult(int Created);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record StartTopic;

    internal static void MapTopics(this RouteGroupBuilder cards)
    {
        cards.MapGet("/topics", List).Produces<TopicSummary[]>().ProducesProblem(404);
        cards.MapPost("/topics/{topicId}", Start).Produces<TopicResult>()
            .ProducesProblem(400).ProducesProblem(404);
    }

    private static async Task<bool?> Supported(Guid courseId, LearningDb db, CancellationToken ct)
    {
        var languages = await db.Courses.Where(c => c.Id == courseId)
            .Select(c => new { c.StudyLanguage, c.ExplanationLanguage }).SingleOrDefaultAsync(ct);
        if (languages == null) return null;
        return BaseLanguage(languages.StudyLanguage, "en") && BaseLanguage(languages.ExplanationLanguage, "ru");

        static bool BaseLanguage(string code, string language) =>
            code.Equals(language, StringComparison.OrdinalIgnoreCase) ||
            code.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IResult> List(Guid courseId, LearningDb db, CancellationToken ct)
    {
        var supported = await Supported(courseId, db, ct);
        if (supported == null) return TypedResults.NotFound();
        if (!supported.Value) return TypedResults.Ok(Array.Empty<TopicSummary>());

        var ids = CardTopics.Catalog.SelectMany(t => t.Cards.Select(c => c.Id)).ToArray();
        var started = await db.Flashcards.Where(c => c.CourseId == courseId && ids.Contains(c.Id))
            .Select(c => c.Id).ToHashSetAsync(ct);
        return TypedResults.Ok(CardTopics.Catalog.Select(t => new TopicSummary(t.Id, t.TitleRu, t.TitleEn,
            t.Cards.Length, t.Cards.Any(c => started.Contains(c.Id)))).ToArray());
    }

    private static async Task<IResult> Start(Guid courseId, string topicId, StartTopic request,
        LearningDb db, CancellationToken ct)
    {
        var topic = CardTopics.Catalog.SingleOrDefault(t => t.Id == topicId);
        if (topic == null || await Supported(courseId, db, ct) != true) return TypedResults.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CardSlot.LockDeck(db, courseId, ct);
        var ids = topic.Cards.Select(c => c.Id).ToArray();
        var fronts = topic.Cards.Select(c => c.Front).ToArray();
        // Archived cards and edited originals keep their slots. A matching manual pair keeps its own source.
        var existing = await db.Flashcards
            .Where(c => c.CourseId == courseId && (ids.Contains(c.Id) || fronts.Contains(c.Front)))
            .Select(c => new { c.Id, c.Front, c.Back }).ToArrayAsync(ct);
        var pairs = topic.Cards.Select(c => (c.Front, c.Back)).ToHashSet();
        pairs.ExceptWith(existing.Select(c => (c.Front, c.Back)));
        await CardSlot.ExcludeAutomaticPairs(db, courseId, pairs, ct);

        var created = 0;
        foreach (var card in topic.Cards)
        {
            if (existing.Any(c => c.Id == card.Id) || !pairs.Remove((card.Front, card.Back))) continue;
            db.Flashcards.Add(new Flashcard
            {
                OwnerId = db.OwnerId, CourseId = courseId, Id = card.Id,
                Front = card.Front, Back = card.Back, Context = card.Context
            });
            created++;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok(new TopicResult(created));
    }
}
