using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class CardTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record Course(Guid Id);
    private record Card(Guid Id, string Front, string Back, string Context, long Version, bool Archived);
    private static Card Example() => new(Guid.NewGuid(), "забронировать", "to book", "I'd like to book a room.", 1, false);

    private static async Task<Guid> CourseId(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<Course[]>("/api/courses"))!).Id;

    private static string Cards(Guid course) => $"/api/courses/{course}/cards";
    private static async Task<string> Cards(HttpClient client) => Cards(await CourseId(client));

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Card[]> List(HttpClient client, string path) =>
        await Read<Card[]>(await client.GetAsync(path));

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, Card card) =>
        client.PostAsJsonAsync(path, new { card.Id, card.Front, card.Back, card.Context });

    private static Task<HttpResponseMessage> Put(HttpClient client, string path, Card card) =>
        client.PutAsJsonAsync($"{path}/{card.Id}", new { card.Front, card.Back, card.Context, card.Version, card.Archived });

    [Fact]
    public async Task ParallelRetriesCreateOneCardAndChangedPayloadConflicts()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Cards(client);
        var card = Example();
        var padded = card with { Front = $" {card.Front}", Back = $"{card.Back} ", Context = $"\t{card.Context}" };
        var replies = await Task.WhenAll(Post(client, path, padded), Post(client, path, card));
        foreach (var reply in replies)
            Assert.Equal(card, await Read<Card>(reply, HttpStatusCode.Created));

        Card[] changes = [card with { Front = "заказать" }, card with { Back = "to reserve" }, card with { Context = "" }];
        foreach (var change in changes)
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, path, change)).StatusCode);
        Assert.Equal(card, Assert.Single(await List(client, path)));

        var another = new Card(Guid.NewGuid(), card.Front, "to reserve", "", 1, false);
        var added = await client.PostAsJsonAsync(path, new { another.Id, another.Front, another.Back });
        Assert.Equal(another, await Read<Card>(added, HttpStatusCode.Created));
        Assert.Equal([another, card], await List(client, path));
    }

    [Fact]
    public async Task BothSidesAndContextSurviveArchivingRestartAndRestoration()
    {
        var owner = Guid.NewGuid();
        var original = Example();
        var edited = new Card(original.Id, "бронь", "reservation", "I have a reservation.", 1, false);
        var archived = edited with { Version = 3, Archived = true };
        await using (var app = database.CreateApp(owner))
        {
            using var client = app.CreateClient();
            var path = await Cards(client);
            (await Post(client, path, original)).EnsureSuccessStatusCode();
            var saved = await Read<Card>(await Put(client, path, edited));
            Assert.Equal(edited with { Version = 2 }, saved);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, path, original)).StatusCode);
            Assert.Equal(archived, await Read<Card>(await Put(client, path, saved with { Archived = true })));
            Assert.Equal(archived, await Read<Card>(await Post(client, path, edited), HttpStatusCode.Created));
        }

        await using var restarted = database.CreateApp(owner);
        using var phone = restarted.CreateClient();
        var url = await Cards(phone);
        Assert.Equal(archived, Assert.Single(await List(phone, url)));
        var restored = await Read<Card>(await Put(phone, url, archived with { Archived = false }));
        Assert.Equal(edited with { Version = 4 }, restored);
        Assert.Equal(restored, Assert.Single(await List(phone, url)));
    }

    [Fact]
    public async Task ConcurrentEditsToOppositeSidesCannotSilentlyOverwriteEachOther()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Cards(client);
        var card = Example();
        (await Post(client, path, card)).EnsureSuccessStatusCode();
        var front = card with { Front = "бронировать" };
        var back = card with { Back = "to reserve" };
        var replies = await Task.WhenAll(Put(client, path, front), Put(client, path, back));
        Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.OK);
        var expected = (winner == replies[0] ? front : back) with { Version = 2 };
        Assert.Equal(expected, await Read<Card>(winner));
        var stale = await Put(client, path, card with { Archived = true });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(expected, Assert.Single(await List(client, path)));
        var revision = Assert.Single(await History(client, $"{path}/{card.Id}/history"));
        AssertRevision(card, revision);
    }

    [Fact]
    public async Task CardIdsAreScopedToTheOwnerAndCourse()
    {
        await using var first = database.CreateApp();
        using var owner = first.CreateClient();
        var path = await Cards(owner);
        var card = Example();
        (await Post(owner, path, card)).EnsureSuccessStatusCode();
        var course = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Travel", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var travelPath = $"/api/courses/{course.Id}/cards";
        Assert.Empty(await List(owner, travelPath));
        var travel = card with { Context = "Can I book a flight?" };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(owner, travelPath, travel)).StatusCode);
        Assert.Equal(travel, await Read<Card>(await Post(owner, travelPath, travel), HttpStatusCode.Created));

        await using var second = database.CreateApp();
        using var other = second.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, path, Example())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, path, travel)).StatusCode);
        var otherPath = await Cards(other);
        Assert.Empty(await List(other, otherPath));
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, otherPath, travel)).StatusCode);
        Assert.Equal(card, Assert.Single(await List(owner, path)));
        Assert.Equal(travel, Assert.Single(await List(owner, travelPath)));
    }

    [Fact]
    public async Task CardWritesValidateTextLimitsAndRejectReviewData()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Cards(client);
        var card = new Card(Guid.NewGuid(), new string('a', 500), new string('b', 1000), new string('c', 1000), 1, false);
        Card[] invalid =
        [
            card with { Front = " " }, card with { Back = "\t" }, card with { Context = "a\0b" },
            card with { Front = card.Front + "x" }, card with { Back = card.Back + "x" },
            card with { Context = card.Context + "x" }
        ];
        foreach (var request in invalid.Append(card with { Id = Guid.Empty }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, path, request)).StatusCode);
        var extra = await client.PostAsJsonAsync(path, new { card.Id, card.Front, card.Back, reviewState = "known" });
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
        Assert.Empty(await List(client, path));
        Assert.Equal(card, await Read<Card>(await Post(client, path, card), HttpStatusCode.Created));
        foreach (var request in invalid.Append(card with { Version = 0 }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, path, request)).StatusCode);
        var url = $"{path}/{card.Id}";
        var missingArchive = await client.PutAsJsonAsync(url, new { card.Front, card.Back, card.Version });
        var review = await client.PutAsJsonAsync(url, new { card.Front, card.Back, card.Version, card.Archived, rating = 4 });
        Assert.All([missingArchive, review], reply => Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode));
        Assert.Equal(card, Assert.Single(await List(client, path)));
    }
}
