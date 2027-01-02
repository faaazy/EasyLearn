using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace EasyLearn.Tests;

internal sealed record TopicInfo(string Id, string TitleRu, string TitleEn, int Count, [property: JsonRequired] bool Started);
internal sealed record StartedTopic([property: JsonRequired] int Created);
internal sealed record SourcedCard(Guid Id, Guid CourseId, string Source, string? TopicId, string? TopicTitleRu,
    string? TopicTitleEn, string Front, string Back, string Context, long Version, bool Archived);

public sealed partial class CardTests
{
    private static Task<HttpResponseMessage> StartTopic(HttpClient client, string path, string topic) =>
        client.PostAsJsonAsync($"{path}/topics/{topic}", new { });

    [Fact]
    public async Task StartingATopicConcurrentlyAddsOneDeckAndPreservesArchivedEdits()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = Cards(course);
        var catalog = await Read<TopicInfo[]>(await client.GetAsync($"{path}/topics"));
        Assert.Equal(["hotel", "cafe", "travel"], catalog.Select(t => t.Id));
        Assert.All(catalog, t => Assert.False(t.Started));
        Assert.Empty(await List(client, path));

        var results = await Task.WhenAll(StartTopic(client, path, "hotel"), StartTopic(client, path, "hotel"));
        var counts = await Task.WhenAll(results.Select(r => Read<StartedTopic>(r)));
        Assert.Equal([0, 6], counts.Select(r => r.Created).Order());
        var deck = await Read<SourcedCard[]>(await client.GetAsync(path));
        Assert.Equal(catalog[0].Count, deck.Length);
        Assert.Equal(deck, await Read<SourcedCard[]>(await client.GetAsync("/api/cards")));
        Assert.All(deck, c =>
        {
            Assert.Equal(("topic", "hotel", "В отеле", "At the hotel"), (c.Source, c.TopicId, c.TopicTitleRu, c.TopicTitleEn));
            Assert.Equal(course, c.CourseId);
            Assert.NotEmpty(c.Context);
        });

        var original = (await List(client, path))[0];
        var edited = await Read<SourcedCard>(await Put(client, path, original with { Front = "Правка", Archived = true }));
        Assert.Equal(("topic", "hotel"), (edited.Source, edited.TopicId));
        Assert.Equal(0, (await Read<StartedTopic>(await StartTopic(client, path, "hotel"))).Created);
        Assert.Contains(edited, await Read<SourcedCard[]>(await client.GetAsync(path)));
        Assert.Equal(5, (await List(client, "/api/cards")).Length);
        var after = await Read<TopicInfo[]>(await client.GetAsync($"{path}/topics"));
        Assert.Equal("hotel", Assert.Single(after, t => t.Started).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, path, original)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/courses/{course}/mistakes",
            new { original.Id, original = "abc", correction = "def" })).StatusCode);
    }

    [Fact]
    public async Task TopicSkipsExistingPairsAndRespectsSourceWithinEachCourse()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = Cards(course);
        var manual = Example() with { Front = "Что вы посоветуете?", Back = "What do you recommend?" };
        (await Post(client, path, manual)).EnsureSuccessStatusCode();
        var word = await AddWord(client, course, "Could we have the bill, please?", "Можно счёт, пожалуйста?");
        (await Generate(client, course, Guid.NewGuid(), word)).EnsureSuccessStatusCode();
        Assert.Equal(4, (await Read<StartedTopic>(await StartTopic(client, path, "cafe"))).Created);
        var deck = await Read<SourcedCard[]>(await client.GetAsync(path));
        Assert.Equal(6, deck.Length);
        Assert.Equal(manual.Id, Assert.Single(deck, c => c.Source == "manual").Id);
        var vocabulary = Assert.Single(deck, c => c.Source == "vocabulary");
        Assert.Null(vocabulary.TopicId);
        var card = Assert.Single(await List(client, path), c => c.Id == vocabulary.Id);
        Assert.Equal("vocabulary", (await Read<SourcedCard>(await Put(client, path, card with { Back = "Check, please!" }))).Source);
        var other = await Read<Course>(await client.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        Assert.Equal(6, (await Read<StartedTopic>(await StartTopic(client, Cards(other.Id), "cafe"))).Created);
        var all = await Read<SourcedCard[]>(await client.GetAsync("/api/cards"));
        Assert.Equal(10, all.Count(c => c.TopicId == "cafe"));
        Assert.Equal(6, all.Count(c => c.CourseId == course));
    }

    [Fact]
    public async Task TopicCatalogChecksLanguageOwnershipAndPayload()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Cards(client);
        var english = await Read<Course>(await client.PostAsJsonAsync("/api/courses",
            new { title = "English", studyLanguage = "en", explanationLanguage = "en" }), HttpStatusCode.Created);
        Assert.Empty(await Read<TopicInfo[]>(await client.GetAsync($"{Cards(english.Id)}/topics")));
        Assert.Equal(HttpStatusCode.NotFound, (await StartTopic(client, Cards(english.Id), "hotel")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await StartTopic(client, path, "unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"{path}/topics/travel", new { back = "Override" })).StatusCode);
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{path}/topics")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await StartTopic(stranger, path, "travel")).StatusCode);
        Assert.Empty(await List(client, path));
    }
}

public sealed partial class MistakeTests
{
    [Fact]
    public async Task TopicSkipsAnAutomaticPairAndTheEditedCardKeepsItsMistakeSource()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var path = $"/api/courses/{course.Id}";
        var mistake = Example() with { Original = "Это место свободно?", Correction = "Is this seat free?" };
        (await Post(client, $"{path}/mistakes", mistake)).EnsureSuccessStatusCode();
        var lesson = await Messages(client, course.Id, "lesson");
        await Say(client, lesson, mistake.Original);
        await Say(client, lesson, mistake.Original);
        var reply = await client.PostAsJsonAsync($"{path}/cards/topics/travel", new { });
        Assert.Equal(5, (await Read<StartedTopic>(reply)).Created);
        var deck = await Read<SourcedCard[]>(await client.GetAsync("/api/cards"));
        Assert.Equal(6, deck.Length);
        Assert.Equal((mistake.Id, "mistake"), (deck[0].Id, deck[0].Source));
        var original = (await Deck(client))[0];
        var edited = await Read<SourcedCard>(await EditCard(client, original with { Context = "Seat 21" }));
        Assert.Equal("mistake", edited.Source);
        (await Put(client, $"{path}/mistakes", mistake with { Archived = true })).EnsureSuccessStatusCode();
        Assert.Contains(edited, await Read<SourcedCard[]>(await client.GetAsync("/api/cards")));
    }
}
