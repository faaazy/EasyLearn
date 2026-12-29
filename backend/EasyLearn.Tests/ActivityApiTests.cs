using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed class ActivityApiTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string Path = "/api/activity";
    private const string Day = "2024-02-29";
    private record Course(Guid Id);
    private record Recent(Guid CourseId, string Kind);
    private record CoverChoice(Guid CourseId, string Cover);
    private record Mark(Guid CourseId, string Day, string Kind);
    private record State(long Version, Recent? Recent, CoverChoice[] Covers, Mark[] Marks);
    private static readonly State Empty = new(0, null, [], []);

    private static async Task<Guid> CourseId(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<Course[]>("/api/courses"))!).Id;

    private static async Task<State> Read(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<State>())!;
    }

    private static async Task<State> Get(HttpClient client) => await Read(await client.GetAsync(Path));
    private static async Task<State> Patch(HttpClient client, object change) =>
        await Read(await client.PatchAsJsonAsync(Path, change));

    [Fact]
    public async Task LatestConversationAndVersionedEditsSurviveRestart()
    {
        var owner = Guid.NewGuid();
        State expected;
        await using (var app = database.CreateApp(owner))
        {
            using var client = app.CreateClient();
            var courseId = await CourseId(client);
            Assert.Equivalent(Empty, await Get(client), strict: true);
            var recent = new { type = "recent", courseId, kind = "lesson" };
            var first = await Patch(client, recent);
            Assert.Equivalent(Empty with { Recent = new(courseId, "lesson") }, first, strict: true);
            await Patch(client, new { type = "cover", courseId, cover = "lake", version = 0 });
            await Patch(client, new { type = "mark", courseId, day = Day, kind = "grammar", done = true, version = 1 });
            var latest = await Patch(client, recent with { kind = "speaking" });
            expected = new(2, new(courseId, "speaking"), [new(courseId, "lake")], [new(courseId, Day, "grammar")]);
            Assert.Equivalent(expected, latest, strict: true);
        }

        await using var restarted = database.CreateApp(owner);
        using var phone = restarted.CreateClient();
        Assert.Equivalent(expected, await Get(phone), strict: true);
        var change = new { type = "cover", courseId = expected.Recent!.CourseId, cover = "london", version = 2 };
        var updated = await Patch(phone, change);
        Assert.Equivalent(expected with { Version = 3, Covers = [new(change.courseId, "london")] }, updated, strict: true);
    }

    [Fact]
    public async Task MarkingTwiceAndUndoingOnlyAffectsTheSelectedDayAndKind()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var courseId = await CourseId(client);
        var mark = new { type = "mark", courseId, day = Day, kind = "lesson", done = true, version = 0L };
        var first = await Patch(client, mark);
        var repeat = await Patch(client, mark with { version = first.Version });
        Assert.Equal(new Mark(courseId, Day, "lesson"), Assert.Single(repeat.Marks));
        var next = await Patch(client, mark with { day = "2024-03-01", version = repeat.Version });
        var both = await Patch(client, mark with { kind = "grammar", version = next.Version });
        var undone = await Patch(client, mark with { done = false, version = both.Version });
        Mark[] remaining = [new(courseId, Day, "grammar"), new(courseId, "2024-03-01", "lesson")];
        Assert.Equivalent(remaining, undone.Marks, strict: true);
        Assert.Equivalent(undone, await Get(client), strict: true);
    }

    [Fact]
    public async Task ConcurrentFirstEditsWithTheSameVersionHaveOneWinner()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var courseId = await CourseId(client);
        var cover = new { type = "cover", courseId, cover = "lake", version = 0 };
        var mark = new { type = "mark", courseId, day = Day, kind = "lesson", done = true, version = 0 };
        var replies = await Task.WhenAll(client.PatchAsJsonAsync(Path, cover), client.PatchAsJsonAsync(Path, mark));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK);
        var expected = winner == replies[0]
            ? new State(1, null, [new(courseId, "lake")], [])
            : new State(1, null, [], [new(courseId, Day, "lesson")]);
        Assert.Equivalent(expected, await Read(winner), strict: true);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync(Path, cover)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync(Path, mark)).StatusCode);
        Assert.Equivalent(expected, await Get(client), strict: true);
    }

    [Fact]
    public async Task AnotherOwnerCannotSeeActivityOrReferToTheCourse()
    {
        await using var first = database.CreateApp();
        using var owner = first.CreateClient();
        var courseId = await CourseId(owner);
        var recent = new { type = "recent", courseId, kind = "lesson" };
        var cover = new { type = "cover", courseId, cover = "lake", version = 0 };
        var mark = new { type = "mark", courseId, day = Day, kind = "lesson", done = true, version = 0 };
        await Patch(owner, recent);
        await Patch(owner, cover);
        var saved = await Patch(owner, mark with { version = 1 });

        await using var second = database.CreateApp();
        using var other = second.CreateClient();
        Assert.Equivalent(Empty, await Get(other), strict: true);
        foreach (var request in new object[] { recent, cover, mark, recent with { courseId = Guid.NewGuid() } })
            Assert.Equal(HttpStatusCode.NotFound, (await other.PatchAsJsonAsync(Path, request)).StatusCode);
        Assert.Equivalent(Empty, await Get(other), strict: true);
        Assert.Equivalent(saved, await Get(owner), strict: true);
    }

    [Fact]
    public async Task InvalidChangesLeaveActivityEmpty()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var courseId = await CourseId(client);
        var mark = new { type = "mark", courseId, day = Day, kind = "lesson", done = true, version = 0 };
        object[] invalid =
        [
            new { type = "unknown", courseId }, new { type = "recent", courseId, kind = "unknown" },
            new { type = "cover", courseId, cover = "lake" },
            new { type = "cover", courseId, cover = "unknown", version = 0 },
            mark with { day = "2025-02-29" }, mark with { day = "2024-2-9" }, mark with { kind = "unknown" },
            new { mark.type, courseId, mark.day, mark.kind, mark.version },
            new { mark.type, courseId, mark.day, mark.kind, mark.done }
        ];
        foreach (var request in invalid)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync(Path, request)).StatusCode);
        Assert.Equivalent(Empty, await Get(client), strict: true);
    }
}
