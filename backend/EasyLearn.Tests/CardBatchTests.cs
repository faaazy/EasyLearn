using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

internal sealed record BatchCandidate(Guid Id, long Version, string Front, string Back, string Context);
internal sealed record BatchSummary(Guid Id, DateTimeOffset CreatedAt, int Count, string[] Fronts,
    [property: JsonRequired] DateTimeOffset? UndoneAt, [property: JsonRequired] int ArchivedCount);
internal sealed record BatchPreview(BatchCandidate[] Candidates, BatchSummary[] Batches);

public sealed partial class CardTests
{
    private static async Task<BatchCandidate> AddWord(HttpClient client, Guid course, string term, string meaning,
        string context = "", Guid? id = null)
    {
        var item = new { id = id ?? Guid.NewGuid(), term, meaning, context };
        (await client.PostAsJsonAsync($"/api/courses/{course}/vocabulary", item)).EnsureSuccessStatusCode();
        return new(item.id, 1, meaning, term, context);
    }

    private static async Task EditWord(HttpClient client, Guid course, BatchCandidate item, bool archived = false) =>
        (await client.PutAsJsonAsync($"/api/courses/{course}/vocabulary/{item.Id}",
            new { term = item.Back, meaning = item.Front, item.Context, item.Version, archived })).EnsureSuccessStatusCode();

    private static string Batches(Guid course) => $"{Cards(course)}/batches";

    private static async Task<BatchPreview> PreviewBatch(HttpClient client, Guid course) =>
        await Read<BatchPreview>(await client.GetAsync(Batches(course)));

    private static Task<HttpResponseMessage> Generate(HttpClient client, Guid course, Guid id,
        params BatchCandidate[] words) =>
        client.PostAsJsonAsync(Batches(course), new { id, items = words.Select(w => new { w.Id, w.Version }) });

    private static Task<HttpResponseMessage> Undo(HttpClient client, Guid course, Guid id) =>
        client.PostAsJsonAsync($"{Batches(course)}/{id}/undo", new { });

    [Fact]
    public async Task BatchPreviewExcludesArchivedWordsAndDuplicatePairsEvenWithDifferentContexts()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = Cards(course);
        var old = await AddWord(client, course, "book", "книга", "A long book.");
        var latest = await AddWord(client, course, "book", "книга", "My favorite book.");
        var verb = await AddWord(client, course, "book", "бронировать");
        var hidden = await AddWord(client, course, "train", "поезд");
        await EditWord(client, course, hidden, archived: true);
        var manual = Example();
        var match = await AddWord(client, course, manual.Back, manual.Front);
        (await Post(client, path, manual)).EnsureSuccessStatusCode();
        var preview = await PreviewBatch(client, course);
        Assert.Equal([verb, latest], preview.Candidates);
        Assert.Empty(preview.Batches);
        Assert.Equal(manual, Assert.Single(await List(client, path)));

        var archived = await Read<Card>(await Put(client, path, manual with { Archived = true }));
        Assert.Equal(preview.Candidates, (await PreviewBatch(client, course)).Candidates);
        var id = Guid.NewGuid();
        foreach (var unavailable in new[] { old, match, hidden with { Version = 2 } })
            Assert.Equal(HttpStatusCode.Conflict, (await Generate(client, course, id, latest, unavailable)).StatusCode);
        Assert.Empty((await PreviewBatch(client, course)).Batches);
        Assert.Equal(archived, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task StaleBatchIsRejectedAtomicallyAndConcurrentRetriesSaveOnlyTheSelectedVersions()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var first = await AddWord(client, course, "train", "поезд");
        var second = await AddWord(client, course, "book", "книга");
        var skipped = await AddWord(client, course, "ticket", "билет");
        await EditWord(client, course, second with { Context = "I read this book." });
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Generate(client, course, id, first, second)).StatusCode);
        Assert.Empty(await List(client, Cards(course)));
        var preview = await PreviewBatch(client, course);
        Assert.Empty(preview.Batches);
        var edited = second with { Version = 2, Context = "I read this book." };
        Assert.Contains(edited, preview.Candidates);

        var replies = await Task.WhenAll(Generate(client, course, id, first, edited),
            Generate(client, course, id, edited, first));
        var batch = await Read<BatchSummary>(replies[0], HttpStatusCode.Created);
        Assert.Equivalent(batch, await Read<BatchSummary>(replies[1], HttpStatusCode.Created), strict: true);
        Assert.NotEqual(default, batch.CreatedAt);
        Assert.Equal(TimeSpan.Zero, batch.CreatedAt.Offset);
        Assert.Equal((id, 2, 0), (batch.Id, batch.Count, batch.ArchivedCount));
        Assert.Null(batch.UndoneAt);
        foreach (var changed in new[] { second, skipped })
            Assert.Equal(HttpStatusCode.Conflict, (await Generate(client, course, id, first, changed)).StatusCode);
        var after = await PreviewBatch(client, course);
        Assert.Equal([skipped], after.Candidates);
        Assert.Equivalent(batch, Assert.Single(after.Batches), strict: true);
        var cards = await List(client, Cards(course));
        Assert.Equal(2, cards.Length);
        Assert.Equal(cards.OrderBy(card => card.Id).Select(card => card.Front), batch.Fronts);
        foreach (var word in new[] { first, edited })
        {
            var card = Assert.Single(cards, c => c.Back == word.Back);
            Assert.NotEqual(word.Id, card.Id);
            Assert.Equal(new Card(card.Id, word.Front, word.Back, word.Context, 1, false), card);
        }
    }

    [Fact]
    public async Task OverlappingBatchesOnTwoServersHaveOneWinnerWithoutPartialWrites()
    {
        var owner = Guid.NewGuid();
        await using var first = database.CreateApp(owner);
        using var desktop = first.CreateClient();
        var course = await CourseId(desktop);
        var a = await AddWord(desktop, course, "ticket", "билет");
        var shared = await AddWord(desktop, course, "book", "книга");
        var b = await AddWord(desktop, course, "train", "поезд");
        await using var second = database.CreateApp(owner);
        using var phone = second.CreateClient();
        var replies = await Task.WhenAll(Generate(desktop, course, Guid.NewGuid(), a, shared),
            Generate(phone, course, Guid.NewGuid(), b, shared));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
        var batch = await Read<BatchSummary>(winner, HttpStatusCode.Created);
        var preview = await PreviewBatch(phone, course);
        Assert.Equivalent(batch, Assert.Single(preview.Batches), strict: true);
        Assert.Equal(winner == replies[0] ? b : a, Assert.Single(preview.Candidates));
        Assert.Equal(2, (await List(desktop, Cards(course))).Length);
    }

    [Fact]
    public async Task UndoArchivesOnlyUntouchedCardsAndRestorationPreservesTheScheduleAndReviewLog()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = Cards(course);
        var first = await AddWord(client, course, "ticket", "билет");
        var second = await AddWord(client, course, "train", "поезд");
        var third = await AddWord(client, course, "journey", "путешествие");
        var id = Guid.NewGuid();
        await Read<BatchSummary>(await Generate(client, course, id, first, second, third), HttpStatusCode.Created);
        var cards = await List(client, path);
        var reviewed = Assert.Single(cards, c => c.Back == first.Back);
        var original = Assert.Single(cards, c => c.Back == second.Back);
        var changed = await Read<Card>(await Put(client, path, original with { Front = "электричка" }));
        var thirdCard = Assert.Single(cards, c => c.Back == third.Back);
        var archived = await Read<Card>(await Put(client, path, thirdCard with { Archived = true }));
        var kept = await Read<Card>(await Put(client, path, archived with { Archived = false }));
        var grade = new { eventId = Guid.NewGuid(), rating = 3, cardVersion = reviewed.Version, reviewVersion = 0 };
        (await client.PostAsJsonAsync($"{path}/{reviewed.Id}/reviews", grade)).EnsureSuccessStatusCode();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var state = await db.ReviewStates.AsNoTracking().SingleAsync();
        var log = await db.ReviewLogs.AsNoTracking().SingleAsync();

        await EditWord(client, course, second with { Front = "состав" });
        var extra = await AddWord(client, course, "station", "станция");
        var newer = await Read<BatchSummary>(await Generate(client, course, Guid.NewGuid(), extra), HttpStatusCode.Created);
        var replies = await Task.WhenAll(Undo(client, course, id), Undo(client, course, id));
        var undone = await Read<BatchSummary>(replies[0]);
        Assert.Equivalent(undone, await Read<BatchSummary>(replies[1]), strict: true);
        Assert.NotNull(undone.UndoneAt);
        Assert.Equal(TimeSpan.Zero, undone.UndoneAt.Value.Offset);
        Assert.Equal((id, 3, 1), (undone.Id, undone.Count, undone.ArchivedCount));
        Assert.Contains(changed.Front, undone.Fronts);
        var preview = await PreviewBatch(client, course);
        Assert.Equal([newer.Id, id], preview.Batches.Select(batch => batch.Id));
        Assert.Equivalent(undone, preview.Batches[1], strict: true);
        Assert.Empty(preview.Candidates);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Generate(client, course, Guid.NewGuid(), second with { Version = 2 })).StatusCode);

        var after = await List(client, path);
        Assert.Contains(changed, after);
        Assert.Contains(kept, after);
        Assert.Contains(after, card => card.Back == extra.Back && !card.Archived);
        AssertRevision(original, Assert.Single(await History(client, $"{path}/{original.Id}/history")));
        var hidden = Assert.Single(after, card => card.Archived);
        Assert.Equal(reviewed with { Version = 2, Archived = true }, hidden);
        Assert.DoesNotContain(await List(client, "/api/cards"), card => card.Id == reviewed.Id);
        var restored = await Read<Card>(await Put(client, path, hidden with { Archived = false }));
        Assert.Equivalent(undone, await Read<BatchSummary>(await Undo(client, course, id)), strict: true);
        var retry = await Generate(client, course, id, first, second, third);
        Assert.Equivalent(undone, await Read<BatchSummary>(retry, HttpStatusCode.Created), strict: true);
        var active = await List(client, "/api/cards");
        Assert.Equal(4, active.Length);
        Assert.Contains(restored, active);
        Assert.Equivalent(state, await db.ReviewStates.AsNoTracking().SingleAsync(), strict: true);
        Assert.Equivalent(log, await db.ReviewLogs.AsNoTracking().SingleAsync(), strict: true);
    }

    [Fact]
    public async Task ConcurrentManualEditAndUndoCannotSilentlyOverwriteEachOther()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var word = await AddWord(client, course, "book", "книга");
        var id = Guid.NewGuid();
        (await Generate(client, course, id, word)).EnsureSuccessStatusCode();
        var path = Cards(course);
        var card = Assert.Single(await List(client, path));
        var edit = card with { Back = "a book" };
        var replies = await Task.WhenAll(Put(client, path, edit), Undo(client, course, id));
        var batch = await Read<BatchSummary>(replies[1]);
        var saved = Assert.Single(await List(client, path));
        if (replies[0].StatusCode == HttpStatusCode.Conflict)
        {
            Assert.Equal(1, batch.ArchivedCount);
            Assert.Equal(card with { Version = 2, Archived = true }, saved);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, replies[0].StatusCode);
            Assert.Equal(0, batch.ArchivedCount);
            Assert.Equal(edit with { Version = 2 }, saved);
        }
    }

    [Fact]
    public async Task BatchIdsAndVocabularyReferencesAreScopedToTheOwnerAndCourse()
    {
        await using var app = database.CreateApp();
        using var owner = app.CreateClient();
        var course = await CourseId(owner);
        var word = await AddWord(owner, course, "book", "книга");
        var id = Guid.NewGuid();
        (await Generate(owner, course, id, word)).EnsureSuccessStatusCode();
        var other = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        await using var another = database.CreateApp();
        using var stranger = another.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(Batches(course))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Generate(stranger, course, id, word)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Undo(stranger, course, id)).StatusCode);
        foreach (var (client, target) in new[] { (owner, other.Id), (stranger, await CourseId(stranger)) })
        {
            Assert.Empty((await PreviewBatch(client, target)).Batches);
            Assert.Equal(HttpStatusCode.NotFound, (await Undo(client, target, id)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Generate(client, target, id, word)).StatusCode);
            await AddWord(client, target, word.Back, word.Front, id: word.Id);
            Assert.Equal(word, Assert.Single((await PreviewBatch(client, target)).Candidates));
            (await Generate(client, target, id, word)).EnsureSuccessStatusCode();
            Assert.Equal(1, (await Read<BatchSummary>(await Undo(client, target, id))).ArchivedCount);
        }
        Assert.False(Assert.Single(await List(owner, Cards(course))).Archived);
        Assert.Null(Assert.Single((await PreviewBatch(owner, course)).Batches).UndoneAt);
    }

    [Fact]
    public async Task InvalidBatchRequestsCannotInjectTextOrChangeTheDeck()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var word = await AddWord(client, course, "book", "книга");
        var id = Guid.NewGuid();
        var item = new { word.Id, word.Version };
        object[] invalid =
        [
            new { id = Guid.Empty, items = new[] { item } }, new { id }, new { id, items = Array.Empty<object>() },
            new { id, items = new object?[] { null } }, new { id, items = new[] { item, item } },
            new { id, items = new[] { new { id = Guid.Empty, word.Version } } },
            new { id, items = new[] { new { word.Id, version = 0 } } },
            new { id, items = new[] { new { word.Id, version = "1" } } },
            new { id, items = new[] { new { word.Id, word.Version, front = "custom" } } },
            new { id, items = new[] { item }, archivedCount = 1 },
            new { id, items = Enumerable.Range(1, 51).Select(_ => new { id = Guid.NewGuid(), version = 1 }) }
        ];
        foreach (var request in invalid)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Batches(course), request)).StatusCode);
        Assert.Empty((await PreviewBatch(client, course)).Batches);
        Assert.Empty(await List(client, Cards(course)));
    }
}
