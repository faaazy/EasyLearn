using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class ImportTests
{
    private record MethodPreview(Guid CourseId, string CourseTitle, string Method, string Trial, string Version);
    private record MethodRequest(string Method, string Version, bool Confirmed);
    private record Profile(string Method, string Note);

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public async Task MethodPreviewMatchesNextLessonTurnWithoutChangingHistoryOrNotes(string language)
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var created = await client.PostAsJsonAsync("/api/courses",
            new { title = "Travel", studyLanguage = "en", explanationLanguage = language });
        var course = (await created.Content.ReadFromJsonAsync<CourseView>())!.Id;
        var settings = $"/api/courses/{course}/profile";
        var profile = new Profile("Short replies", "Learn at lunchtime");
        (await client.PatchAsJsonAsync(settings, profile)).EnsureSuccessStatusCode();
        var id = (await Saved(await Start(client, course, total: 1))).Id;
        await Saved(await Send(client, id, 0, First));
        var path = $"/api/imports/{id}/method";
        var conversations = $"/api/courses/{course}/conversations";
        var before = (await client.GetFromJsonAsync<Conversation[]>(conversations))!;
        var lesson = Assert.Single(before, c => c.Kind == "lesson");
        var messages = $"/api/conversations/{lesson.Id}/messages";
        var history = await client.GetStringAsync(messages);
        var preview = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        Assert.Equal(course, preview.CourseId);
        Assert.Equal("Travel", preview.CourseTitle);
        Assert.Equal(profile.Method, preview.Method);
        Assert.Equal(preview, await client.GetFromJsonAsync<MethodPreview>(path));
        Assert.Equal(profile, await client.GetFromJsonAsync<Profile>(settings));

        var request = new MethodRequest(new string('x', 2000), preview.Version, true);
        var replies = await Task.WhenAll(client.PostAsJsonAsync(path, request), client.PostAsJsonAsync(path, request));
        Assert.All(replies, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Equal(profile with { Method = request.Method }, await client.GetFromJsonAsync<Profile>(settings));
        Assert.Equal(history, await client.GetStringAsync(messages));
        Assert.Equal(before, await client.GetFromJsonAsync<Conversation[]>(conversations));

        var updated = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        Assert.NotEqual(preview.Version, updated.Version);
        Assert.Equal(preview.Trial, updated.Trial);
        var answer = new { clientMessageId = Guid.NewGuid(), text = "Hello!" };
        (await client.PostAsJsonAsync(messages, answer)).EnsureSuccessStatusCode();
        var after = (await client.GetFromJsonAsync<Conversation[]>(conversations))!;
        Assert.Equal(preview.Trial, Assert.Single(after, c => c.Id == lesson.Id).LastTask);
        var stale = request with { Method = "Outdated", Version = updated.Version };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, stale)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, request)).StatusCode);
        var next = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        Assert.NotEqual(updated.Trial, next.Trial);
        Assert.Equal(request.Method, next.Method);
    }

    [Fact]
    public async Task MethodRequiresCompletedOwnedBranchAndExplicitValidConfirmation()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var id = (await Saved(await Start(client, await CourseId(client)))).Id;
        var path = $"/api/imports/{id}/method";
        var request = new MethodRequest("Short replies", "version", true);
        await Saved(await Send(client, id, 0, First));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path, request)).StatusCode);
        await Saved(await Send(client, id, 1, Last));
        var preview = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        request = request with { Version = preview.Version };

        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(path, request)).StatusCode);
        foreach (var bad in new[]
        {
            request with { Confirmed = false }, request with { Method = " " }, request with { Method = "a\0b" },
            request with { Method = new string('x', 2001) }, request with { Version = "" }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, bad)).StatusCode);
        Assert.Equal(preview, await client.GetFromJsonAsync<MethodPreview>(path));
    }

    [Fact]
    public async Task ProfileChangesInvalidatePreviewAndConcurrentMethodChoicesCannotOverwriteEachOther()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        await Saved(await Send(client, id, 0, First, Last));
        var path = $"/api/imports/{id}/method";
        var settings = $"/api/courses/{course}/profile";
        var preview = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        var stale = new MethodRequest("First draft", preview.Version, true);
        (await client.PatchAsJsonAsync(settings, new { note = "Changed" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, stale)).StatusCode);
        var current = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        Assert.Equal(preview.Method, current.Method);

        var first = stale with { Version = current.Version };
        var second = first with { Method = "Second draft" };
        var replies = await Task.WhenAll(client.PostAsJsonAsync(path, first), client.PostAsJsonAsync(path, second));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = replies[0].IsSuccessStatusCode ? first : second;
        var edit = new { expectedMethod = preview.Method, method = "Old tab" };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync(settings, edit)).StatusCode);
        Assert.Equal(new Profile(winner.Method, "Changed"), await client.GetFromJsonAsync<Profile>(settings));
    }
}
