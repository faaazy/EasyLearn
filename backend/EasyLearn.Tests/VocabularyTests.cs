using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed class VocabularyTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record Course(Guid Id);
    private record Item(Guid Id, string Term, string Meaning, string Context, long Version = 1, bool Archived = false);
    private static Item Example() => new(Guid.NewGuid(), "book", "книга", "I read a book.");

    private static async Task<string> Vocabulary(HttpClient client)
    {
        var course = Assert.Single((await client.GetFromJsonAsync<Course[]>("/api/courses"))!);
        return $"/api/courses/{course.Id}/vocabulary";
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Item[]> List(HttpClient client, string path) =>
        await Read<Item[]>(await client.GetAsync(path));

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, Item item) =>
        client.PostAsJsonAsync(path, new { item.Id, item.Term, item.Meaning, item.Context });

    private static Task<HttpResponseMessage> Put(HttpClient client, string path, Item item) =>
        client.PutAsJsonAsync($"{path}/{item.Id}", new { item.Term, item.Meaning, item.Context, item.Version, item.Archived });

    [Fact]
    public async Task ExamplesAreLiteralCourseScopedAndExcludeTheSavedContext()
    {
        await using var app = database.CreateApp();
        using var owner = app.CreateClient();
        var path = await Vocabulary(owner);
        var item = Example() with { Term = "RESERVATION", Context = "" };
        (await Post(owner, path, item)).EnsureSuccessStatusCode();
        var url = $"{path}/{item.Id}/examples";
        Assert.Equal(["I have a reservation."], await Read<string[]>(await owner.GetAsync(url)));
        (await Put(owner, path, item with { Context = "I have a reservation." })).EnsureSuccessStatusCode();
        Assert.Empty(await Read<string[]>(await owner.GetAsync(url)));
        var partial = Example() with { Term = "serv" };
        (await Post(owner, path, partial)).EnsureSuccessStatusCode();
        Assert.Empty(await Read<string[]>(await owner.GetAsync($"{path}/{partial.Id}/examples")));
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
        var course = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var second = $"/api/courses/{course.Id}/vocabulary";
        (await Post(owner, second, item)).EnsureSuccessStatusCode();
        Assert.Empty(await Read<string[]>(await owner.GetAsync($"{second}/{item.Id}/examples")));
    }

    [Fact]
    public async Task ParallelRetriesCreateOneItemAndChangedPayloadConflicts()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Vocabulary(client);
        var item = Example();
        var padded = item with { Term = " book ", Meaning = " книга ", Context = " I read a book. " };
        var replies = await Task.WhenAll(Post(client, path, item), Post(client, path, padded));
        foreach (var reply in replies)
            Assert.Equal(item, await Read<Item>(reply, HttpStatusCode.Created));

        var changed = await Post(client, path, item with { Meaning = "бронировать" });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(item, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task CorrectionSurvivesLateRetryAndArchivedItemCanBeRestoredAfterRestart()
    {
        var owner = Guid.NewGuid();
        var item = Example();
        var corrected = new Item(item.Id, "to book", "забронировать", "Can I book a room?", 2);
        var archived = corrected with { Archived = true, Version = 3 };
        await using (var app = database.CreateApp(owner))
        {
            using var client = app.CreateClient();
            var path = await Vocabulary(client);
            (await Post(client, path, item)).EnsureSuccessStatusCode();
            Assert.Equal(corrected, await Read<Item>(await Put(client, path, corrected with { Version = 1 })));
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, path, item)).StatusCode);
            Assert.Equal(archived, await Read<Item>(await Put(client, path, corrected with { Archived = true })));
        }

        await using var restarted = database.CreateApp(owner);
        using var phone = restarted.CreateClient();
        var url = await Vocabulary(phone);
        Assert.Equal(archived, Assert.Single(await List(phone, url)));
        var restored = await Read<Item>(await Put(phone, url, archived with { Archived = false }));
        Assert.Equal(corrected with { Version = 4 }, restored);
        Assert.Equal(restored, Assert.Single(await List(phone, url)));
    }

    [Fact]
    public async Task ConcurrentEditAndArchiveAtTheSameVersionHaveOneWinner()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Vocabulary(client);
        var item = Example();
        (await Post(client, path, item)).EnsureSuccessStatusCode();
        var edit = item with { Context = "Here is your book." };
        var archive = item with { Archived = true };
        var replies = await Task.WhenAll(Put(client, path, edit), Put(client, path, archive));
        Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.OK);
        var expected = (winner == replies[0] ? edit : archive) with { Version = 2 };
        Assert.Equal(expected, await Read<Item>(winner));
        Assert.Equal(HttpStatusCode.Conflict, (await Put(client, path, item)).StatusCode);
        Assert.Equal(expected, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task ItemsAreIsolatedByOwnerAndCourseEvenWithTheSameId()
    {
        await using var first = database.CreateApp();
        using var owner = first.CreateClient();
        var path = await Vocabulary(owner);
        var item = Example();
        (await Post(owner, path, item)).EnsureSuccessStatusCode();
        var course = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Travel", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var secondPath = $"/api/courses/{course.Id}/vocabulary";
        Assert.Empty(await List(owner, secondPath));
        var change = item with { Meaning = "забронировать", Context = "Book a hotel." };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(owner, secondPath, change)).StatusCode);
        Assert.Equal(change, await Read<Item>(await Post(owner, secondPath, change), HttpStatusCode.Created));

        await using var second = database.CreateApp();
        using var stranger = second.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, path, Example())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, path, change)).StatusCode);
        var ownPath = await Vocabulary(stranger);
        Assert.Empty(await List(stranger, ownPath));
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, ownPath, change)).StatusCode);
        Assert.Equal(item, Assert.Single(await List(owner, path)));
        Assert.Equal(change, Assert.Single(await List(owner, secondPath)));
    }

    [Fact]
    public async Task TextLimitsApplyToCreatesAndEditsAndInvalidRequestsLeaveTheVersionUnchanged()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Vocabulary(client);
        var item = new Item(Guid.NewGuid(), new string('a', 160), new string('b', 500), new string('c', 1000));
        Item[] invalid =
        [
            item with { Term = " " }, item with { Meaning = "\t" }, item with { Context = "a\0b" },
            item with { Term = item.Term + "x" }, item with { Meaning = item.Meaning + "x" },
            item with { Context = item.Context + "x" }
        ];
        foreach (var request in invalid.Append(item with { Id = Guid.Empty }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, path, request)).StatusCode);
        Assert.Empty(await List(client, path));
        Assert.Equal(item, await Read<Item>(await Post(client, path, item), HttpStatusCode.Created));
        foreach (var request in invalid.Append(item with { Version = 0 }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, path, request)).StatusCode);
        var missingArchive = await client.PutAsJsonAsync($"{path}/{item.Id}", new { item.Term, item.Meaning, item.Version });
        Assert.Equal(HttpStatusCode.BadRequest, missingArchive.StatusCode);
        Assert.Equal(item, Assert.Single(await List(client, path)));

        var optional = Example() with { Context = "" };
        var added = await client.PostAsJsonAsync(path, new { optional.Id, optional.Term, optional.Meaning });
        Assert.Equal(optional, await Read<Item>(added, HttpStatusCode.Created));
        Assert.Equal([optional, item], await List(client, path));
    }
}
