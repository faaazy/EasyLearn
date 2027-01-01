using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class MistakeTests
{
    private record DeckCard(Guid Id, Guid CourseId, string Front, string Back, string Context,
        long Version, bool Archived, int Occurrences);

    private static async Task<DeckCard[]> Deck(HttpClient client, Guid? course = null) =>
        await Read<DeckCard[]>(await client.GetAsync(course is null ? "/api/cards" : $"/api/courses/{course}/cards"));

    private static Task<HttpResponseMessage> EditCard(HttpClient client, DeckCard card) =>
        client.PutAsJsonAsync($"/api/courses/{card.CourseId}/cards/{card.Id}",
            new { card.Front, card.Back, card.Context, card.Version, card.Archived });

    [Fact]
    public async Task PersonalDeckRanksAcrossCoursesWithoutCombiningOccurrencesOrExposingOtherOwners()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var first = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var second = await Read<Course>(await client.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var item = Example();
        var a = await Messages(client, first.Id, "lesson");
        var b = await Messages(client, second.Id, "speaking");
        foreach (var course in new[] { first, second })
            (await Post(client, $"/api/courses/{course.Id}/mistakes", item)).EnsureSuccessStatusCode();
        await Say(client, a, item.Original);
        await Say(client, b, item.Original);
        Assert.Empty(await Deck(client));

        await Say(client, a, item.Original);
        var card = new DeckCard(item.Id, first.Id, item.Original, item.Correction, item.Context, 1, false, 2);
        Assert.Equal(card, Assert.Single(await Deck(client)));
        Assert.Empty(await Deck(client, second.Id));
        await Say(client, b, item.Original);
        await Say(client, b, item.Original);
        var other = card with { CourseId = second.Id, Occurrences = 3 };
        var manual = new DeckCard(Guid.NewGuid(), first.Id, "билет", "ticket", "", 1, false, 0);
        (await client.PostAsJsonAsync($"/api/courses/{first.Id}/cards", new { manual.Id, manual.Front, manual.Back }))
            .EnsureSuccessStatusCode();
        Assert.Equal([other, card, manual], await Deck(client));
        Assert.Equal([card, manual], await Deck(client, first.Id));
        Assert.Equal(other, Assert.Single(await Deck(client, second.Id)));

        await using var another = database.CreateApp();
        using var stranger = another.CreateClient();
        Assert.Empty(await Deck(stranger));
        Assert.Equal(HttpStatusCode.NotFound, (await EditCard(stranger, other)).StatusCode);
        Assert.Equal([other, card, manual], await Deck(client));
    }

    [Fact]
    public async Task ANewlyFrequentMistakePreventsGeneratingTheSamePairFromVocabulary()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var path = $"/api/courses/{course.Id}";
        var mistake = Example();
        (await Post(client, $"{path}/mistakes", mistake)).EnsureSuccessStatusCode();
        var word = new { id = Guid.NewGuid(), term = mistake.Correction, meaning = mistake.Original };
        (await client.PostAsJsonAsync($"{path}/vocabulary", word)).EnsureSuccessStatusCode();
        var batches = $"{path}/cards/batches";
        var before = await Read<BatchPreview>(await client.GetAsync(batches));
        Assert.Equal(word.id, Assert.Single(before.Candidates).Id);
        var lesson = await Messages(client, course.Id, "lesson");
        await Say(client, lesson, mistake.Original);
        await Say(client, lesson, mistake.Original);

        var request = new { id = Guid.NewGuid(), items = new[] { new { word.id, version = 1 } } };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(batches, request)).StatusCode);
        var after = await Read<BatchPreview>(await client.GetAsync(batches));
        Assert.Empty(after.Candidates);
        Assert.Empty(after.Batches);
        Assert.Equal(mistake.Id, Assert.Single(await Deck(client)).Id);
    }

    [Fact]
    public async Task AutomaticCardsFollowTheirSourceUntilEditedAndNeverReplaceAnOverride()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var mistakes = $"/api/courses/{course.Id}/mistakes";
        var item = Example() with { Context = "" };
        var lesson = await Messages(client, course.Id, "lesson");
        await Say(client, lesson, item.Original);
        await Say(client, lesson, item.Original);
        (await Post(client, mistakes, item)).EnsureSuccessStatusCode();
        var initial = Assert.Single(await Deck(client));
        Assert.Equal(item.Explanation, initial.Context);
        var source = await Read<Mistake>(await Put(client, mistakes, item with { Context = "Yesterday." }));
        var updated = Assert.Single(await Deck(client));
        Assert.Equal(initial with { Version = source.Version, Context = source.Context }, updated);
        Assert.Equal(HttpStatusCode.Conflict, (await EditCard(client, initial)).StatusCode);
        var history = $"/api/courses/{course.Id}/cards/{updated.Id}/history";
        Assert.Empty(await Read<CardRevisionResponse[]>(await client.GetAsync(history)));

        var edit = updated with { Front = "My prompt", Back = "My answer" };
        var replies = await Task.WhenAll(EditCard(client, edit), EditCard(client, edit with { Back = "Different" }));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK);
        var saved = edit with { Version = edit.Version + 1, Back = winner == replies[0] ? edit.Back : "Different" };
        Assert.Equal(saved, Assert.Single(await Deck(client, course.Id)));
        (await Put(client, mistakes, source with { Correction = "I walked home.", Context = "Another example." }))
            .EnsureSuccessStatusCode();
        await Say(client, lesson, item.Original);
        Assert.Equal(saved with { Occurrences = 3 }, Assert.Single(await Deck(client)));
        var revision = Assert.Single(await Read<CardRevisionResponse[]>(await client.GetAsync(history)));
        Assert.Equal((updated.Version, updated.Front, updated.Back, updated.Context),
            (revision.Version, revision.Front, revision.Back, revision.Context));
    }

    [Fact]
    public async Task ArchivingAnAutomaticCardPreventsRegeneration()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var item = Example();
        var mistakes = $"/api/courses/{course.Id}/mistakes";
        (await Post(client, mistakes, item)).EnsureSuccessStatusCode();
        var lesson = await Messages(client, course.Id, "lesson");
        await Say(client, lesson, item.Original);
        await Say(client, lesson, item.Original);
        var archivedSource = await Read<Mistake>(await Put(client, mistakes, item with { Archived = true }));
        Assert.Empty(await Deck(client));
        (await Put(client, mistakes, archivedSource with { Archived = false })).EnsureSuccessStatusCode();
        var generated = Assert.Single(await Deck(client));
        (await EditCard(client, generated with { Archived = true })).EnsureSuccessStatusCode();
        await Say(client, lesson, item.Original);
        Assert.Empty(await Deck(client));
        var archived = Assert.Single(await Deck(client, course.Id));
        Assert.True(archived.Archived);
        Assert.Equal(generated.Version + 1, archived.Version);
        (await EditCard(client, archived with { Archived = false })).EnsureSuccessStatusCode();
        Assert.Equal(generated with { Version = archived.Version + 1, Occurrences = 3 }, Assert.Single(await Deck(client)));
        var history = $"/api/courses/{course.Id}/cards/{generated.Id}/history";
        Assert.Empty(await Read<CardRevisionResponse[]>(await client.GetAsync(history)));
    }

    [Fact]
    public async Task ManualCardCreatedBeforeTheThresholdIsNotDuplicated()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var item = Example();
        (await Post(client, $"/api/courses/{course.Id}/mistakes", item)).EnsureSuccessStatusCode();
        var cards = $"/api/courses/{course.Id}/cards";
        var manual = new DeckCard(item.Id, course.Id, "Yesterday I … home.", "went", "", 1, false, 1);
        (await client.PostAsJsonAsync(cards, new { manual.Id, manual.Front, manual.Back })).EnsureSuccessStatusCode();
        Assert.Equal(manual, Assert.Single(await Deck(client)));
        var lesson = await Messages(client, course.Id, "grammar");
        await Say(client, lesson, item.Original);
        await Say(client, lesson, item.Original);
        Assert.Equal(manual with { Occurrences = 2 }, Assert.Single(await Deck(client, course.Id)));
    }
}
