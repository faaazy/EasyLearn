using System.Net;
using System.Net.Http.Json;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

internal sealed record CardRevisionResponse(long Version, string Front, string Back, string Context,
    DateTimeOffset ReplacedAt);

public sealed partial class CardTests
{
    private static async Task<CardRevisionResponse[]> History(HttpClient client, string path) =>
        await Read<CardRevisionResponse[]>(await client.GetAsync(path));

    private static void AssertRevision(Card expected, CardRevisionResponse actual)
    {
        Assert.Equal((expected.Version, expected.Front, expected.Back, expected.Context),
            (actual.Version, actual.Front, actual.Back, actual.Context));
        Assert.NotEqual(default, actual.ReplacedAt);
        Assert.Equal(TimeSpan.Zero, actual.ReplacedAt.Offset);
    }

    [Fact]
    public async Task RestoringPreviousTextRequiresCurrentVersionAndPreservesTheScheduleAndReviewLog()
    {
        var owner = Guid.NewGuid();
        await using var app = database.CreateApp(owner);
        using var client = app.CreateClient();
        var path = await Cards(client);
        var original = Example();
        var url = $"{path}/{original.Id}";
        (await Post(client, path, original)).EnsureSuccessStatusCode();
        Assert.Empty(await History(client, $"{url}/history"));
        var edited = await Read<Card>(await Put(client, path, original with
        {
            Front = "бронь", Back = "reservation", Context = ""
        }));
        var grade = new { eventId = Guid.NewGuid(), rating = 3, cardVersion = edited.Version, reviewVersion = 0 };
        (await client.PostAsJsonAsync($"{url}/reviews", grade)).EnsureSuccessStatusCode();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var state = await db.ReviewStates.AsNoTracking().SingleAsync();
        var log = await db.ReviewLogs.AsNoTracking().SingleAsync();

        await using var restarted = database.CreateApp(owner);
        using var phone = restarted.CreateClient();
        var previous = Assert.Single(await History(phone, $"{url}/history"));
        AssertRevision(original, previous);
        var rollback = edited with { Front = previous.Front, Back = previous.Back, Context = previous.Context };
        var archived = await Read<Card>(await Put(client, path, edited with { Archived = true }));
        Assert.Equal(HttpStatusCode.Conflict, (await Put(phone, path, rollback)).StatusCode);
        Assert.Equal([previous], await History(phone, $"{url}/history"));
        var saved = await Read<Card>(await Put(phone, path, rollback with
        {
            Version = archived.Version, Archived = archived.Archived
        }));
        Assert.Equal(original with { Version = archived.Version + 1, Archived = true }, saved);
        Assert.Equal(saved, Assert.Single(await List(client, path)));
        Assert.Collection(await History(client, $"{url}/history"),
            latest => AssertRevision(archived, latest), oldest => Assert.Equal(previous, oldest));
        Assert.Equivalent(state, await db.ReviewStates.AsNoTracking().SingleAsync(), strict: true);
        Assert.Equivalent(log, await db.ReviewLogs.AsNoTracking().SingleAsync(), strict: true);
    }

    [Fact]
    public async Task HistoryPagesByExclusiveVersionAndSkipsUnchangedText()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = await Cards(client);
        var card = Example();
        var url = $"{path}/{card.Id}/history";
        (await Post(client, path, card)).EnsureSuccessStatusCode();
        card = await Read<Card>(await Put(client, path, card with { Back = $" {card.Back} " }));
        card = await Read<Card>(await Put(client, path, card with { Archived = true }));
        card = await Read<Card>(await Put(client, path, card with { Archived = false }));
        Assert.Empty(await History(client, url));

        var replaced = new List<Card>();
        for (var i = 0; i < 22; i++)
        {
            replaced.Add(card);
            card = await Read<Card>(await Put(client, path, card with { Context = $"Example {i}" }));
        }
        replaced.Reverse();
        var first = await History(client, url);
        Assert.Equal(20, first.Length);
        var next = await History(client, $"{url}?before={first[^1].Version}&limit=1");
        var last = await History(client, $"{url}?before={Assert.Single(next).Version}");
        Assert.Empty(await History(client, $"{url}?before={Assert.Single(last).Version}"));
        Assert.Equal(replaced.Select(c => c.Version), first.Concat(next).Concat(last).Select(c => c.Version));
        foreach (var query in new[] { "before=0", "limit=0", "limit=101" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}?{query}")).StatusCode);
    }

    [Fact]
    public async Task HistoryIsScopedToTheOwnerCourseAndCard()
    {
        await using var app = database.CreateApp();
        using var owner = app.CreateClient();
        var path = await Cards(owner);
        var card = Example();
        var suffix = $"/{card.Id}/history";
        (await Post(owner, path, card)).EnsureSuccessStatusCode();
        (await Put(owner, path, card with { Front = "бронировать" })).EnsureSuccessStatusCode();
        var other = Example();
        (await Post(owner, path, other)).EnsureSuccessStatusCode();
        Assert.Empty(await History(owner, $"{path}/{other.Id}/history"));

        var course = await Read<Course>(await owner.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" }), HttpStatusCode.Created);
        var secondPath = $"/api/courses/{course.Id}/cards";
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(secondPath + suffix)).StatusCode);
        (await Post(owner, secondPath, card)).EnsureSuccessStatusCode();
        Assert.Empty(await History(owner, secondPath + suffix));

        await using var another = database.CreateApp();
        using var stranger = another.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path + suffix)).StatusCode);
        var ownPath = await Cards(stranger);
        (await Post(stranger, ownPath, card)).EnsureSuccessStatusCode();
        Assert.Empty(await History(stranger, ownPath + suffix));
        AssertRevision(card, Assert.Single(await History(owner, path + suffix)));
    }
}
