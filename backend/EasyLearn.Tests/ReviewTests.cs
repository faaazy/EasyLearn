using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

public sealed class ReviewTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record Course(Guid Id);
    private record Branch(Guid Id, string Kind);
    private record Card(Guid CourseId, Guid Id, string Back, long Version, bool Archived,
        [property: JsonRequired] long ReviewVersion, [property: JsonRequired] DateTimeOffset? DueAt);
    private record Grade(Guid EventId, int Rating, long CardVersion, long ReviewVersion);
    private record Receipt(DateTimeOffset DueAt, long ReviewVersion, string Algorithm);

    private static string Cards(Guid course) => $"/api/courses/{course}/cards";
    private static string Reviews(Card card) => $"{Cards(card.CourseId)}/{card.Id}/reviews";
    private static Grade Rate(Card card, int rating = 3) => new(Guid.NewGuid(), rating, card.Version, card.ReviewVersion);

    private static async Task<Guid> CourseId(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<Course[]>("/api/courses"))!).Id;

    private static async Task<Card> Load(HttpClient client, Guid? course = null) =>
        Assert.Single((await client.GetFromJsonAsync<Card[]>(course == null ? "/api/cards" : Cards(course.Value)))!);

    private static async Task<Card> Create(HttpClient client, Guid? course = null, Guid? id = null)
    {
        var path = Cards(course ?? await CourseId(client));
        (await client.PostAsJsonAsync(path, new { id = id ?? Guid.NewGuid(), front = "билет", back = "ticket" }))
            .EnsureSuccessStatusCode();
        return Assert.Single((await client.GetFromJsonAsync<Card[]>(path))!);
    }

    private static async Task<Card> Edit(HttpClient client, Card card)
    {
        (await client.PutAsJsonAsync($"{Cards(card.CourseId)}/{card.Id}",
            new { front = "билет", card.Back, card.Version, card.Archived })).EnsureSuccessStatusCode();
        return await Load(client, card.CourseId);
    }

    private static async Task<Receipt> Read(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<Receipt>())!;
    }

    [Fact]
    public async Task ConcurrentRetriesOnTwoServersPersistOneEventAndOneUtcSchedule()
    {
        var owner = Guid.NewGuid();
        await using var first = database.CreateApp(owner);
        using var desktop = first.CreateClient();
        var card = await Create(desktop);
        Assert.Null(card.DueAt);
        Assert.Equal(0, card.ReviewVersion);
        Assert.Equal(card, await Load(desktop));

        await using var second = database.CreateApp(owner);
        using var phone = second.CreateClient();
        var grade = Rate(card);
        var url = Reviews(card);
        var results = await Task.WhenAll(desktop.PostAsJsonAsync(url, grade), phone.PostAsJsonAsync(url, grade));
        var receipt = await Read(results[0]);
        Assert.Equal(receipt, await Read(results[1]));
        Assert.Equal(1, receipt.ReviewVersion);
        Assert.Equal(TimeSpan.Zero, receipt.DueAt.Offset);
        Assert.False(string.IsNullOrWhiteSpace(receipt.Algorithm));
        var scheduled = card with { DueAt = receipt.DueAt, ReviewVersion = 1 };
        Assert.Equal(scheduled, await Load(phone, card.CourseId));
        Assert.Equal(scheduled, await Load(desktop));

        await using var scope = first.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var state = await db.ReviewStates.SingleAsync();
        var log = await db.ReviewLogs.SingleAsync();
        Assert.Equal((card.CourseId, card.Id, 1L), (state.CourseId, state.CardId, state.Version));
        Assert.False(string.IsNullOrWhiteSpace(state.StateJson));
        Assert.Equal((receipt.Algorithm, receipt.DueAt), (state.Algorithm, state.DueAt));
        Assert.Equal((card.CourseId, card.Id, grade.EventId), (log.CourseId, log.CardId, log.EventId));
        Assert.Equal((grade.Rating, grade.CardVersion, 1L), (log.Rating, log.CardVersion, log.ReviewVersion));
        Assert.Equal((receipt.Algorithm, receipt.DueAt), (log.Algorithm, log.DueAt));
        Assert.Equal(TimeSpan.Zero, log.ReviewedAt.Offset);
        Assert.True(log.ReviewedAt < log.DueAt);
    }

    [Fact]
    public async Task ConcurrentDifferentGradesCannotAdvanceTheSameScheduleTwice()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var card = await Create(client);
        var url = Reviews(card);
        var replies = await Task.WhenAll(client.PostAsJsonAsync(url, Rate(card, 1)),
            client.PostAsJsonAsync(url, Rate(card, 4)));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = await Read(Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(card with { DueAt = winner.DueAt, ReviewVersion = 1 }, await Load(client));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.Equal(1, await db.ReviewLogs.CountAsync());
    }

    [Fact]
    public async Task OldReceiptsSurviveLaterReviewsEditsArchiveAndRestart()
    {
        var owner = Guid.NewGuid();
        await using var app = database.CreateApp(owner);
        using var client = app.CreateClient();
        var card = await Create(client);
        var url = Reviews(card);
        var first = Rate(card, 1);
        var receipt = await Read(await client.PostAsJsonAsync(url, first));
        var edited = await Edit(client, card with { Back = "a ticket" });
        Assert.Equal((2L, 1L, receipt.DueAt), (edited.Version, edited.ReviewVersion, edited.DueAt));
        var stale = Rate(edited) with { CardVersion = card.Version };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(url, stale)).StatusCode);
        var next = await Read(await client.PostAsJsonAsync(url, Rate(edited, 2)));
        Assert.Equal(2, next.ReviewVersion);
        var archived = await Edit(client, edited with { Archived = true });
        Assert.Equal((2L, next.DueAt), (archived.ReviewVersion, archived.DueAt));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(url, Rate(archived))).StatusCode);

        await using var restarted = database.CreateApp(owner);
        using var other = restarted.CreateClient();
        Assert.Equal(receipt, await Read(await other.PostAsJsonAsync(url, first)));
        Assert.Equal(archived, await Load(other, card.CourseId));
        var restored = await Edit(other, archived with { Archived = false });
        Assert.Equal(archived with { Archived = false, Version = archived.Version + 1 }, restored);
        Assert.Equal(restored, await Load(other));
        await using var scope = restarted.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var versions = await db.ReviewLogs.OrderBy(r => r.ReviewVersion).Select(r => r.CardVersion).ToArrayAsync();
        Assert.Equal([1L, 2L], versions);
    }

    [Fact]
    public async Task EventIdsCannotBeReusedWithDifferentDataAndSchedulesAreScopedToTheirOwnerAndCourse()
    {
        await using var app = database.CreateApp();
        using var owner = app.CreateClient();
        var card = await Create(owner);
        var grade = Rate(card);
        var receipt = await Read(await owner.PostAsJsonAsync(Reviews(card), grade));
        Grade[] changed = [grade with { Rating = 2 }, grade with { ReviewVersion = 1 }, grade with { CardVersion = 2 }];
        foreach (var request in changed)
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(Reviews(card), request)).StatusCode);

        var created = await owner.PostAsJsonAsync("/api/courses",
            new { title = "Other", studyLanguage = "en", explanationLanguage = "ru" });
        var course = (await created.Content.ReadFromJsonAsync<Course>())!;
        var other = await Create(owner, course.Id, card.Id);
        Assert.Null(other.DueAt);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(Reviews(other), grade)).StatusCode);
        Assert.Equal(other, await Load(owner, other.CourseId));

        await using var another = database.CreateApp();
        using var stranger = another.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(Reviews(card), grade)).StatusCode);
        var own = await Create(stranger, id: card.Id);
        Assert.Null(own.DueAt);
        await Read(await stranger.PostAsJsonAsync(Reviews(own), grade));
        Assert.Equal(card with { ReviewVersion = 1, DueAt = receipt.DueAt }, await Load(owner, card.CourseId));
    }

    [Fact]
    public async Task ReviewingAnAutomaticCardDoesNotFreezeItsTextOrLoseItsScheduleWhenEdited()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = Guid.NewGuid();
        var path = $"/api/courses/{course}";
        var branches = await client.GetFromJsonAsync<Branch[]>($"{path}/conversations");
        var lesson = Assert.Single(branches!, b => b.Kind == "lesson");
        const string original = "I goed home.";
        (await client.PostAsJsonAsync($"{path}/mistakes", new { id, original, correction = "I went home." }))
            .EnsureSuccessStatusCode();
        var url = $"{Cards(course)}/{id}/reviews";
        var grade = new Grade(Guid.NewGuid(), 4, 1, 0);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(url, grade)).StatusCode);
        for (var i = 0; i < 2; i++)
            (await client.PostAsJsonAsync($"/api/conversations/{lesson.Id}/messages",
                new { clientMessageId = Guid.NewGuid(), text = original })).EnsureSuccessStatusCode();
        var card = await Load(client);
        Assert.Equal(0, card.ReviewVersion);
        Assert.Null(card.DueAt);
        var result = await Read(await client.PostAsJsonAsync(url, grade));
        (await client.PutAsJsonAsync($"{path}/mistakes/{id}",
            new { original, correction = "I walked home.", version = 1, archived = false })).EnsureSuccessStatusCode();
        var updated = card with { Back = "I walked home.", Version = 2, ReviewVersion = 1, DueAt = result.DueAt };
        Assert.Equal(updated, await Load(client));
        var saved = await Edit(client, updated with { Back = "I returned home." });
        Assert.Equal(updated with { Back = "I returned home.", Version = 3 }, saved);
    }

    [Fact]
    public async Task InvalidReviewRequestsCannotWriteHistoryOrInjectASchedule()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var card = await Create(client);
        var grade = Rate(card);
        object[] invalid =
        [
            grade with { EventId = Guid.Empty }, grade with { Rating = 0 }, grade with { Rating = 5 },
            grade with { CardVersion = 0 }, grade with { ReviewVersion = -1 },
            new { grade.EventId, grade.Rating, grade.CardVersion },
            new { grade.EventId, rating = "3", grade.CardVersion, grade.ReviewVersion },
            new { grade.EventId, grade.Rating, grade.CardVersion, grade.ReviewVersion, dueAt = DateTimeOffset.UtcNow }
        ];
        foreach (var request in invalid)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Reviews(card), request)).StatusCode);
        Assert.Equal(card, await Load(client));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.False(await db.ReviewLogs.AnyAsync());
        Assert.False(await db.ReviewStates.AnyAsync());
    }
}
