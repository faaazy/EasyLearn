using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace EasyLearn.Tests;

public sealed class CourseApiTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string Courses = "/api/courses";
    private record Course(Guid Id, string Title, string StudyLanguage, string ExplanationLanguage);
    private record Profile(string Method, string Note);
    private record Conversation(Guid Id, string Kind, string? LastTask);
    private record Message(Guid Id, string Role, string Text, Guid? ClientMessageId, DateTimeOffset CreatedAt);
    private record Page(Message[] Items, string? NextBefore);

    private static string ProfileUrl(Course course) => $"{Courses}/{course.Id}/profile";
    private static string Conversations(Course course) => $"{Courses}/{course.Id}/conversations";
    private static string Messages(Conversation conversation) => $"/api/conversations/{conversation.Id}/messages";

    private static async Task<T> Read<T>(HttpResponseMessage response) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidDataException($"Missing response from {response.RequestMessage?.RequestUri}");

    private static async Task<T> Get<T>(HttpClient client, string path) =>
        await Read<T>(await client.GetAsync(path));

    private static async Task<Course> CreateCourse(HttpClient client, string explanationLanguage = "ru") =>
        await Read<Course>(await client.PostAsJsonAsync(Courses,
            new { title = "Practice", studyLanguage = "en", explanationLanguage }));

    private static async Task<Conversation> GetConversation(HttpClient client, Course course, string kind) =>
        Assert.Single(await Get<Conversation[]>(client, Conversations(course)), c => c.Kind == kind);

    [Fact]
    public async Task DevelopmentStartsWithHealthyDatabaseDocumentedApiAndOneSampleCourse()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        (await client.GetAsync("/health/live")).EnsureSuccessStatusCode();
        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();
        var openApi = await Get<JsonElement>(client, "/openapi/v1.json");
        var courses = openApi.GetProperty("paths").GetProperty(Courses);
        Assert.True(courses.TryGetProperty("get", out _));
        Assert.True(courses.TryGetProperty("post", out _));
        var method = openApi.GetProperty("paths").GetProperty("/api/imports/{id}/method");
        Assert.True(method.GetProperty("get").GetProperty("responses").TryGetProperty("200", out _));
        var responses = method.GetProperty("post").GetProperty("responses");
        foreach (var status in new[] { "204", "400", "404", "409" })
            Assert.True(responses.TryGetProperty(status, out _));

        var sample = Assert.Single(await Get<Course[]>(client, Courses));
        Assert.Equal("en", sample.StudyLanguage);
        Assert.False(string.IsNullOrWhiteSpace(sample.Title));
        var branches = await Get<Conversation[]>(client, Conversations(sample));
        Assert.Equal(["grammar", "lesson", "speaking"], branches.Select(c => c.Kind).Order());
    }

    [Fact]
    public async Task CourseRequestIdIsScopedToOwnerAndSafeToRetryConcurrently()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var request = new
        {
            title = "Practice", studyLanguage = "en", explanationLanguage = "ru", clientRequestId = Guid.NewGuid()
        };
        var replies = await Task.WhenAll(client.PostAsJsonAsync(Courses, request), client.PostAsJsonAsync(Courses, request));
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.Created, reply.StatusCode));
        var course = await Read<Course>(replies[0]);
        Assert.Equal(course, await Read<Course>(replies[1]));
        var changed = await client.PostAsJsonAsync(Courses, request with { explanationLanguage = "en" });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var empty = await client.PostAsJsonAsync(Courses, request with { clientRequestId = Guid.Empty });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(course, Assert.Single(await Get<Course[]>(client, Courses), c => c.Title == request.title));

        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.NotEqual(course.Id, (await Read<Course>(await stranger.PostAsJsonAsync(Courses, request))).Id);
    }

    [Fact]
    public async Task MissingDatabaseFailsReadinessButNotLiveness()
    {
        await using var app = database.CreateAppWithMissingDatabase();
        using var client = app.CreateClient();
        (await client.GetAsync("/health/live")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task UpdatingOnlyTheNotePreservesTheMethodAndDisablesResponseCaching()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = ProfileUrl(await CreateCourse(client));
        var original = new Profile("Short dialogues", "Practice weekly");
        (await client.PatchAsJsonAsync(path, original)).EnsureSuccessStatusCode();
        var change = await client.PatchAsJsonAsync(path, new { note = "Practice daily" });
        var expected = original with { Note = "Practice daily" };
        Assert.Equal(expected, await Read<Profile>(change));
        var saved = await client.GetAsync(path);
        Assert.True(saved.Headers.CacheControl?.NoStore);
        Assert.Equal(expected, await Read<Profile>(saved));
    }

    [Fact]
    public async Task ProfilePatchChecksExpectedMethodOnlyWhenWritingTheMethod()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = ProfileUrl(await CreateCourse(client));
        var original = new { expectedMethod = "", method = "Short dialogues", note = "Daily" };
        (await client.PatchAsJsonAsync(path, original)).EnsureSuccessStatusCode();
        var stale = await client.PatchAsJsonAsync(path, original with { method = "Stale", note = "Overwrite" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(new Profile(original.method, original.note), await Get<Profile>(client, path));

        var note = await client.PatchAsJsonAsync(path, new { expectedMethod = "", note = "Weekly" });
        Assert.Equal(new Profile(original.method, "Weekly"), await Read<Profile>(note));
        var method = await client.PatchAsJsonAsync(path, new { expectedMethod = original.method, method = "" });
        Assert.Equal(new Profile("", "Weekly"), await Read<Profile>(method));
    }

    [Fact]
    public async Task CourseProfileAndOnlyTheActiveConversationResumeAfterRestart()
    {
        var owner = Guid.NewGuid();
        var profile = new Profile("Short exercises", "Repeat the article before each noun");
        var send = new { clientMessageId = Guid.NewGuid(), text = "A book and an apple." };
        Course course;
        Conversation grammar;
        Message[] history;
        await using (var app = database.CreateApp(owner))
        {
            using var client = app.CreateClient();
            course = await CreateCourse(client);
            Assert.Equal(new Course(course.Id, "Practice", "en", "ru"), course);
            Assert.Equal(profile, await Read<Profile>(await client.PatchAsJsonAsync(ProfileUrl(course), profile)));
            var branches = await Get<Conversation[]>(client, Conversations(course));
            Assert.Equal(["grammar", "lesson", "speaking"], branches.Select(c => c.Kind).Order());
            Assert.All(branches, branch => Assert.Null(branch.LastTask));
            grammar = Assert.Single(branches, c => c.Kind == "grammar");
            var existing = await client.PostAsJsonAsync(Conversations(course), new { kind = "grammar" });
            Assert.Equal(grammar, await Read<Conversation>(existing));

            var path = Messages(grammar);
            (await client.PostAsJsonAsync(path, send)).EnsureSuccessStatusCode();
            history = (await Get<Page>(client, path)).Items;
            Assert.Collection(history, user =>
            {
                Assert.Equal("user", user.Role);
                Assert.Equal(send.text, user.Text);
                Assert.Equal(send.clientMessageId, user.ClientMessageId);
            }, demo =>
            {
                Assert.Equal("demo", demo.Role);
                Assert.False(string.IsNullOrWhiteSpace(demo.Text));
            });
        }

        await using var restarted = database.CreateApp(owner);
        using var next = restarted.CreateClient();
        Assert.Contains(course, await Get<Course[]>(next, Courses));
        Assert.Equal(profile, await Get<Profile>(next, ProfileUrl(course)));
        Assert.Equal(history[^1].Text, (await GetConversation(next, course, "grammar")).LastTask);
        (await next.PostAsJsonAsync(Messages(grammar), send)).EnsureSuccessStatusCode();
        Assert.Equal(history, (await Get<Page>(next, Messages(grammar))).Items);
        foreach (var kind in new[] { "lesson", "speaking" })
        {
            var untouched = await GetConversation(next, course, kind);
            Assert.Null(untouched.LastTask);
            Assert.Empty((await Get<Page>(next, Messages(untouched))).Items);
        }

        var other = await CreateCourse(next);
        var otherProfile = await Get<Profile>(next, ProfileUrl(other));
        Assert.NotEqual(profile.Note, otherProfile.Note);
        Assert.NotEqual(profile.Method, otherProfile.Method);
        var otherGrammar = await GetConversation(next, other, "grammar");
        Assert.Null(otherGrammar.LastTask);
        Assert.Empty((await Get<Page>(next, Messages(otherGrammar))).Items);
    }

    [Fact]
    public async Task ParallelRetriesPersistExactlyOneTurnAndChangedPayloadConflicts()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = Messages(await GetConversation(client, await CreateCourse(client), "lesson"));
        var send = new { clientMessageId = Guid.NewGuid(), text = "I read a book." };
        var replies = await Task.WhenAll(client.PostAsJsonAsync(path, send), client.PostAsJsonAsync(path, send));
        Assert.All(replies, reply => reply.EnsureSuccessStatusCode());

        var conflict = await client.PostAsJsonAsync(path, new { send.clientMessageId, text = "Changed" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var page = await Get<Page>(client, path);
        Assert.Collection(page.Items, user => Assert.Equal(send.text, user.Text), demo => Assert.Equal("demo", demo.Role));
    }

    [Fact]
    public async Task ConcurrentDistinctMessagesKeepBothTurnsAndLateRetryDoesNotRewindTask()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CreateCourse(client);
        var path = Messages(await GetConversation(client, course, "lesson"));
        var first = new { clientMessageId = Guid.NewGuid(), text = "Good morning." };
        var second = new { clientMessageId = Guid.NewGuid(), text = "Where is the station?" };
        var replies = await Task.WhenAll(client.PostAsJsonAsync(path, first), client.PostAsJsonAsync(path, second));
        Assert.All(replies, reply => reply.EnsureSuccessStatusCode());

        var history = (await Get<Page>(client, path)).Items;
        Assert.Equal(["user", "demo", "user", "demo"], history.Select(m => m.Role));
        Assert.Contains(history, m => m.ClientMessageId == first.clientMessageId && m.Text == first.text);
        Assert.Contains(history, m => m.ClientMessageId == second.clientMessageId && m.Text == second.text);
        var earlier = history[0].ClientMessageId == first.clientMessageId ? first : second;
        (await client.PostAsJsonAsync(path, earlier)).EnsureSuccessStatusCode();
        Assert.Equal(history, (await Get<Page>(client, path)).Items);
        Assert.Equal(history[^1].Text, (await GetConversation(client, course, "lesson")).LastTask);
    }

    [Fact]
    public async Task CursorStartsAtLatestPageAndPreservesOrderAcrossTurnBoundaries()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var path = Messages(await GetConversation(client, await CreateCourse(client), "speaking"));
        string[] phrases = ["Hello.", "How are you?", "Goodbye."];
        foreach (var text in phrases)
            (await client.PostAsJsonAsync(path, new { clientMessageId = Guid.NewGuid(), text })).EnsureSuccessStatusCode();

        var all = await Get<Page>(client, path);
        Assert.Equal(phrases, all.Items.Where(m => m.Role == "user").Select(m => m.Text));
        Assert.Equal(6, all.Items.Select(m => m.Id).Distinct().Count());
        Assert.Equal(all.Items.OrderBy(m => m.CreatedAt), all.Items);
        var latest = await Get<Page>(client, $"{path}?limit=3");
        Assert.Equal(all.Items[^3..], latest.Items);
        Assert.NotNull(latest.NextBefore);
        var older = await Get<Page>(client, $"{path}?limit=3&before={Uri.EscapeDataString(latest.NextBefore)}");
        Assert.Equal(all.Items[..3], older.Items);
        Assert.Null(older.NextBefore);
    }

    [Fact]
    public async Task SecondOwnerCannotReadOrChangeAnotherOwnersCourseOrConversation()
    {
        await using var first = database.CreateApp();
        using var owner = first.CreateClient();
        var course = await CreateCourse(owner);
        var path = Messages(await GetConversation(owner, course, "grammar"));
        var profile = await Get<Profile>(owner, ProfileUrl(course));

        await using var second = database.CreateApp();
        using var other = second.CreateClient();
        Assert.DoesNotContain(await Get<Course[]>(other, Courses), c => c.Id == course.Id);
        foreach (var url in new[] { ProfileUrl(course), Conversations(course), path })
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        var patch = await other.PatchAsJsonAsync(ProfileUrl(course), new Profile("Read aloud", "Daily"));
        var create = await other.PostAsJsonAsync(Conversations(course), new { kind = "lesson" });
        var post = await other.PostAsJsonAsync(path, new { clientMessageId = Guid.NewGuid(), text = "Hello." });
        Assert.All([patch, create, post], r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.Equal(profile, await Get<Profile>(owner, ProfileUrl(course)));
        Assert.Empty((await Get<Page>(owner, path)).Items);
    }

    [Fact]
    public async Task ProductionDoesNotAcceptTheDevelopmentOwner()
    {
        await using var app = database.CreateApp(environment: "Production");
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Courses)).StatusCode);
        var write = await client.PostAsJsonAsync(Courses,
            new { title = "Practice", studyLanguage = "en", explanationLanguage = "ru" });
        Assert.Equal(HttpStatusCode.Unauthorized, write.StatusCode);
    }

    [Fact]
    public async Task InvalidInputAndPageParametersReturnBadRequestAndLeaveHistoryEmpty()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CreateCourse(client);
        var path = Messages(await GetConversation(client, course, "lesson"));
        var invalidCourse = await client.PostAsJsonAsync(Courses,
            new { title = "   ", studyLanguage = "en", explanationLanguage = "en" });
        var invalidProfile = await client.PatchAsJsonAsync(ProfileUrl(course), new Profile("", new string('x', 4001)));
        var invalidKind = await client.PostAsJsonAsync(Conversations(course), new { kind = "unknown" });
        Assert.All([invalidCourse, invalidProfile, invalidKind], r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        foreach (var query in new[] { "?limit=0", "?limit=101", "?before=invalid" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path + query)).StatusCode);
        foreach (var text in new[] { "    ", new string('x', 4001) })
        {
            var result = await client.PostAsJsonAsync(path, new { clientMessageId = Guid.NewGuid(), text });
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        }
        var missingId = await client.PostAsJsonAsync(path, new { clientMessageId = Guid.Empty, text = "Hello." });
        Assert.Equal(HttpStatusCode.BadRequest, missingId.StatusCode);
        Assert.Empty((await Get<Page>(client, path)).Items);
        Assert.Null((await GetConversation(client, course, "lesson")).LastTask);
    }

    [Theory]
    [InlineData("ru", "en")]
    [InlineData("en", "ru")]
    public async Task ErrorUsesUiLanguageAndDemoUsesCourseLanguage(string uiLanguage, string explanationLanguage)
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(uiLanguage);
        var course = await CreateCourse(client, explanationLanguage);
        var path = Messages(await GetConversation(client, course, "speaking"));
        var error = await client.PostAsJsonAsync(path, new { clientMessageId = Guid.NewGuid(), text = "" });
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        var problem = await error.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.False(string.IsNullOrWhiteSpace(problem?.Title));
        Assert.Equal(uiLanguage == "ru", HasCyrillic(problem.Title));

        var send = await client.PostAsJsonAsync(path, new { clientMessageId = Guid.NewGuid(), text = "Hello." });
        send.EnsureSuccessStatusCode();
        var demo = Assert.Single((await Get<Page>(client, path)).Items, m => m.Role == "demo");
        Assert.False(string.IsNullOrWhiteSpace(demo.Text));
        Assert.Equal(explanationLanguage == "ru", HasCyrillic(demo.Text));

        static bool HasCyrillic(string text) => text.Any(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё');
    }
}
