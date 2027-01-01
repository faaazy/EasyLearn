using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class MistakeTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record Course(Guid Id);
    private record Mistake(Guid Id, string Original, string Correction, string Explanation, string Context,
        long Version, bool Archived, int Occurrences);

    private static Mistake Example() => new(Guid.NewGuid(), "I goed home.", "I went home.",
        "У глагола go особая форма прошедшего времени.", "What did you do yesterday?", 1, false, 1);

    private static async Task<string> Mistakes(HttpClient client)
    {
        var course = Assert.Single((await client.GetFromJsonAsync<Course[]>("/api/courses"))!);
        return $"/api/courses/{course.Id}/mistakes";
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Mistake[]> List(HttpClient client, string path) =>
        await Read<Mistake[]>(await client.GetAsync(path));

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, Mistake item) =>
        client.PostAsJsonAsync(path, new { item.Id, item.Original, item.Correction, item.Explanation, item.Context });

    private static Task<HttpResponseMessage> Put(HttpClient client, string path, Mistake item) =>
        client.PutAsJsonAsync($"{path}/{item.Id}",
            new { item.Original, item.Correction, item.Explanation, item.Context, item.Version, item.Archived });

    private record Branch(Guid Id, string Kind);

    private static async Task<string> Messages(HttpClient client, Guid course, string kind)
    {
        var branches = await Read<Branch[]>(await client.GetAsync($"/api/courses/{course}/conversations"));
        return $"/api/conversations/{Assert.Single(branches, b => b.Kind == kind).Id}/messages";
    }

    private static async Task Say(HttpClient client, string path, string text, Guid? id = null) =>
        (await client.PostAsJsonAsync(path, new { clientMessageId = id ?? Guid.NewGuid(), text })).EnsureSuccessStatusCode();

    [Fact]
    public async Task FrequencyCountsDistinctLearnerMessagesAcrossBranchesAndRanksMistakes()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = Assert.Single(await Read<Course[]>(await client.GetAsync("/api/courses")));
        var path = $"/api/courses/{course.Id}/mistakes";
        var lesson = await Messages(client, course.Id, "lesson");
        var grammar = await Messages(client, course.Id, "grammar");
        var first = Example();
        var second = new Mistake(Guid.NewGuid(), "I eated.", "I ate.", "", "", 1, false, 1);
        var latest = new Mistake(Guid.NewGuid(), "london", "London", "", "", 1, false, 1);
        var retryId = Guid.NewGuid();
        await Say(client, lesson, "I goed home! I goed home!", retryId);
        await Say(client, lesson, "I goed home! I goed home!", retryId);
        foreach (var item in new[] { first, second, latest })
            (await Post(client, path, item)).EnsureSuccessStatusCode();
        Assert.Equal([latest, second, first], await List(client, path));

        await Say(client, grammar, "Yesterday I goed home, then stopped.");
        await Say(client, lesson, "I goed homeowner. I eated. London.");
        await Say(client, grammar, "I eated! London.");
        await Say(client, lesson, "londonderry and alondon. I went home.");
        var frequent = first with { Occurrences = 2 };
        Assert.Equal([second with { Occurrences = 2 }, frequent, latest], await List(client, path));
        await Say(client, lesson, "I goed home.");
        Assert.Equal([frequent with { Occurrences = 3 }, second with { Occurrences = 2 }, latest],
            await List(client, path));
        (await Put(client, path, first with { Original = "I goed out.", Correction = "I went out." }))
            .EnsureSuccessStatusCode();
        Assert.Equal(1, Assert.Single(await List(client, path), e => e.Id == first.Id).Occurrences);
    }

    [Fact]
    public async Task FrequencyCannotBeAssignedOnCreateOrUpdate()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Mistakes(client);
        var item = Example();
        var invalid = await client.PostAsJsonAsync(path, new { item.Id, item.Original, item.Correction, occurrences = 2 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(item, await Read<Mistake>(await Post(client, path, item), HttpStatusCode.Created));
        var edit = await client.PutAsJsonAsync($"{path}/{item.Id}",
            new { item.Original, item.Correction, item.Version, item.Archived, occurrences = 2 });
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        Assert.Equal(item, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task ParallelRetriesCreateOneMistakeAndConflictingRetriesCannotReplaceAnyField()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Mistakes(client);
        var item = Example();
        var padded = item with
        {
            Original = $" {item.Original}", Correction = $"{item.Correction} ",
            Explanation = $" {item.Explanation} ", Context = $"\t{item.Context}"
        };
        var replies = await Task.WhenAll(Post(client, path, item), Post(client, path, padded));
        foreach (var reply in replies)
            Assert.Equal(item, await Read<Mistake>(reply, HttpStatusCode.Created));

        Mistake[] changes =
        [
            item with { Original = "I go home." }, item with { Correction = "I walked home." },
            item with { Explanation = "" }, item with { Context = "" }
        ];
        foreach (var change in changes)
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, path, change)).StatusCode);
        Assert.Equal(item, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task EditedMistakeCanBeArchivedAndRestoredAfterRestart()
    {
        var owner = Guid.NewGuid();
        var item = Example();
        var edited = new Mistake(item.Id, "She goed home.", "She went home.", "Go → went.", "Yesterday", 1, false, 1);
        var archived = edited with { Archived = true, Version = 3 };
        await using (var app = database.CreateApp(owner))
        {
            using var client = app.CreateClient();
            var path = await Mistakes(client);
            (await Post(client, path, item)).EnsureSuccessStatusCode();
            var saved = await Read<Mistake>(await Put(client, path, edited));
            Assert.Equal(edited with { Version = 2 }, saved);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, path, item)).StatusCode);
            Assert.Equal(archived, await Read<Mistake>(await Put(client, path, saved with { Archived = true })));
            Assert.Equal(archived, await Read<Mistake>(await Post(client, path, edited), HttpStatusCode.Created));
        }

        await using var restarted = database.CreateApp(owner);
        using var phone = restarted.CreateClient();
        var url = await Mistakes(phone);
        Assert.Equal(archived, Assert.Single(await List(phone, url)));
        var restored = await Read<Mistake>(await Put(phone, url, archived with { Archived = false }));
        Assert.Equal(edited with { Version = 4 }, restored);
        Assert.Equal(restored, Assert.Single(await List(phone, url)));
    }

    [Fact]
    public async Task ConcurrentExplanationAndArchiveChangesHaveOneWinner()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Mistakes(client);
        var item = Example();
        (await Post(client, path, item)).EnsureSuccessStatusCode();
        var edit = item with { Explanation = "Go is an irregular verb." };
        var archive = item with { Archived = true };
        var replies = await Task.WhenAll(Put(client, path, edit), Put(client, path, archive));
        Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, reply => reply.StatusCode == HttpStatusCode.OK);
        var expected = (winner == replies[0] ? edit : archive) with { Version = 2 };
        Assert.Equal(expected, await Read<Mistake>(winner));
        Assert.Equal(HttpStatusCode.Conflict, (await Put(client, path, item)).StatusCode);
        Assert.Equal(expected, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task OwnerAndCourseBoundariesApplyEvenWithTheSameMistakeId()
    {
        await using var first = database.CreateApp();
        using var owner = first.CreateClient();
        var path = await Mistakes(owner);
        var item = Example();
        (await Post(owner, path, item)).EnsureSuccessStatusCode();
        var course = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Travel", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var travelPath = $"/api/courses/{course.Id}/mistakes";
        Assert.Empty(await List(owner, travelPath));
        var travel = item with { Context = "What did you do after your trip?" };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(owner, travelPath, travel)).StatusCode);
        Assert.Equal(travel, await Read<Mistake>(await Post(owner, travelPath, travel), HttpStatusCode.Created));

        await using var second = database.CreateApp();
        using var other = second.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, path, Example())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, path, travel)).StatusCode);
        var ownPath = await Mistakes(other);
        Assert.Empty(await List(other, ownPath));
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, ownPath, travel)).StatusCode);
        Assert.Equal(item, Assert.Single(await List(owner, path)));
        Assert.Equal(travel, Assert.Single(await List(owner, travelPath)));
    }

    [Fact]
    public async Task UnchangedCorrectionIsRejectedAfterTrimmingButCapitalizationCounts()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Mistakes(client);
        var item = new Mistake(Guid.NewGuid(), "london", "London", "", "", 1, false, 1);
        var unchanged = item with { Correction = " london " };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, path, unchanged)).StatusCode);
        var added = await client.PostAsJsonAsync(path, new { item.Id, item.Original, item.Correction });
        Assert.Equal(item, await Read<Mistake>(added, HttpStatusCode.Created));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, path, unchanged)).StatusCode);
        Assert.Equal(item, Assert.Single(await List(client, path)));
    }

    [Fact]
    public async Task InvalidCreatesAndEditsLeaveTheListAndVersionUnchanged()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Mistakes(client);
        var item = new Mistake(Guid.NewGuid(), new string('a', 500), new string('b', 500),
            new string('c', 1000), new string('d', 1000), 1, false, 1);
        Mistake[] invalid =
        [
            item with { Original = "  " }, item with { Correction = "\t" },
            item with { Explanation = "a\0b" }, item with { Context = "a\0b" },
            item with { Original = item.Original + "x" }, item with { Correction = item.Correction + "x" },
            item with { Explanation = item.Explanation + "x" }, item with { Context = item.Context + "x" }
        ];
        foreach (var request in invalid.Append(item with { Id = Guid.Empty }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, path, request)).StatusCode);
        var extra = await client.PostAsJsonAsync(path, new { item.Id, item.Original, item.Correction, mastered = true });
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
        Assert.Empty(await List(client, path));
        Assert.Equal(item, await Read<Mistake>(await Post(client, path, item), HttpStatusCode.Created));
        foreach (var request in invalid.Append(item with { Version = 0 }))
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, path, request)).StatusCode);
        var url = $"{path}/{item.Id}";
        var missingArchive = await client.PutAsJsonAsync(url, new { item.Original, item.Correction, item.Version });
        var stringVersion = await client.PutAsJsonAsync(url,
            new { item.Original, item.Correction, item.Archived, version = "1" });
        Assert.All([missingArchive, stringVersion], reply => Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode));
        Assert.Equal(item, Assert.Single(await List(client, path)));
    }
}
