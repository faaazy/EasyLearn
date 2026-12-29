using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace EasyLearn.Tests;

public sealed class LessonContextTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record Course(Guid Id);
    private record Conversation(Guid Id, string Kind);
    private record Turn(string Role, string Text);
    private record Page(Turn[] Items);

    private static string Path(Guid id) => $"/api/conversations/{id}/lesson-context";

    private static async Task<(Guid Course, Guid Lesson, Guid Grammar)> CreateCourse(HttpClient client)
    {
        var result = await client.PostAsJsonAsync("/api/courses",
            new { title = "Practice", studyLanguage = "en", explanationLanguage = "ru" });
        var course = (await result.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Course>())!;
        var branches = (await client.GetFromJsonAsync<Conversation[]>($"/api/courses/{course.Id}/conversations"))!;
        return (course.Id, Assert.Single(branches, c => c.Kind == "lesson").Id,
            Assert.Single(branches, c => c.Kind == "grammar").Id);
    }

    private static async Task Send(HttpClient client, Guid id, string text)
    {
        var response = await client.PostAsJsonAsync($"/api/conversations/{id}/messages",
            new { clientMessageId = Guid.NewGuid(), text });
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task ContextReflectsCurrentMethodWithoutSharingTheCourseNoteOrAuthorizingExternalUse()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CreateCourse(client);
        var before = await client.GetFromJsonAsync<JsonElement>(Path(course.Lesson));
        Assert.Empty(before.GetProperty("history").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("lastTask").ValueKind);
        var version = before.GetProperty("methodVersion").GetInt64();
        var profile = new { method = "Use short questions.", note = "PRIVATE_COURSE_NOTE" };
        (await client.PatchAsJsonAsync($"/api/courses/{course.Course}/profile", profile)).EnsureSuccessStatusCode();

        var response = await client.GetAsync(Path(course.Lesson));
        Assert.True(response.Headers.CacheControl?.NoStore);
        var context = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(profile.method, context.GetProperty("method").GetString());
        Assert.True(context.GetProperty("methodVersion").GetInt64() > version);
        Assert.Equal("lesson", context.GetProperty("kind").GetString());
        Assert.Equal("en", context.GetProperty("studyLanguage").GetString());
        Assert.Equal("ru", context.GetProperty("explanationLanguage").GetString());
        Assert.False(context.GetProperty("externalAllowed").GetBoolean());
        Assert.Equal(0m, context.GetProperty("budgetUsd").GetDecimal());
        Assert.False(context.TryGetProperty("note", out _));
        Assert.DoesNotContain(profile.note, context.GetRawText());
    }

    [Fact]
    public async Task HistoryContainsOnlyTheLatestEightMessagesOfThisBranchInLessonOrder()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CreateCourse(client);
        for (var index = 1; index <= 5; index++)
            await Send(client, course.Lesson, $"Lesson turn {index}");
        await Send(client, course.Grammar, "Other branch");
        var other = await CreateCourse(client);
        await Send(client, other.Lesson, "Other course");

        var path = $"/api/conversations/{course.Lesson}/messages";
        var messages = (await client.GetFromJsonAsync<Page>(path))!.Items;
        Assert.Equal(10, messages.Length);
        var context = await client.GetFromJsonAsync<JsonElement>(Path(course.Lesson));
        var history = context.GetProperty("history").EnumerateArray()
            .Select(m => new Turn(m.GetProperty("role").GetString()!, m.GetProperty("text").GetString()!));
        Assert.Equal(messages.TakeLast(8), history);
        Assert.Equal(messages[^1].Text, context.GetProperty("lastTask").GetString());
        var grammar = await client.GetFromJsonAsync<JsonElement>(Path(course.Grammar));
        Assert.Equal("grammar", grammar.GetProperty("kind").GetString());
        Assert.Equal(2, grammar.GetProperty("history").GetArrayLength());
        Assert.Equal("Other branch", grammar.GetProperty("history")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task HistoryKeepsOnlyWholeRecentMessagesWithinTheCharacterLimit()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var lesson = (await CreateCourse(client)).Lesson;
        await Send(client, lesson, new string('a', 4000));
        await Send(client, lesson, new string('b', 4000));

        var messages = (await client.GetFromJsonAsync<Page>($"/api/conversations/{lesson}/messages"))!.Items;
        var context = await client.GetFromJsonAsync<JsonElement>(Path(lesson));
        var history = context.GetProperty("history").EnumerateArray().Select(m => m.GetProperty("text").GetString()!);
        Assert.Equal(messages.Skip(1).Select(m => m.Text), history);
    }

    [Fact]
    public async Task ContextIsUnavailableToOtherOwnersAndUnauthenticatedClients()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = Path((await CreateCourse(client)).Lesson);
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path(Guid.NewGuid()))).StatusCode);
        await using var production = database.CreateApp(environment: "Production");
        using var anonymous = production.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }
}
