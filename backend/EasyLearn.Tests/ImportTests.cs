using System.Net;
using System.Net.Http.Json;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

public sealed partial class ImportTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record CourseView(Guid Id);
    private record Progress(Guid Id, int NextOffset);
    private record Item(string Id, string Role, string Text);
    private record Page(Item[] Messages, int? Before);
    private record TaskPreview(Guid CourseId, string? CurrentTask, string Version, Item? Source);
    private record TaskRequest(string Version, string Text, string SourceId, bool Confirmed);
    private record Conversation(Guid Id, string Kind, string? LastTask, Guid? TaskImportId);
    private static readonly Item First = new("1", "user", "Hello");
    private static readonly Item Last = new("2", "assistant", "Good morning");

    private static async Task<Guid> CourseId(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<CourseView[]>("/api/courses"))!).Id;

    private static Task<HttpResponseMessage> Start(HttpClient client, Guid course, string branch = "a",
        bool incomplete = false, bool confirmedIncomplete = false, int total = 2) =>
        client.PostAsJsonAsync($"/api/courses/{course}/imports",
            new { externalChatId = "hotel", branchId = branch, total, incomplete, confirmedIncomplete });

    private static Task<HttpResponseMessage> Send(HttpClient client, Guid id, int offset, params Item[] messages) =>
        client.PostAsJsonAsync($"/api/imports/{id}/batches", new { offset, messages });

    private static async Task<Progress> Saved(HttpResponseMessage response) =>
        (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Progress>())!;

    private record ImportedMistake(Guid Id, int Occurrences);

    [Fact]
    public async Task ImportedMistakesCountEachCompletedUserMessageOnlyOnceAcrossBranches()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = $"/api/courses/{course}";
        var item = new { id = Guid.NewGuid(), original = "I goed home.", correction = "I went home." };
        (await client.PostAsJsonAsync($"{path}/mistakes", item)).EnsureSuccessStatusCode();
        var first = (await Saved(await Start(client, course))).Id;
        var shared = First with { Text = item.original };
        await Saved(await Send(client, first, 0, shared, Last with { Text = item.original }));
        Assert.Empty((await client.GetFromJsonAsync<ImportedMistake[]>($"{path}/cards"))!);

        var second = (await Saved(await Start(client, course, "another", total: 3))).Id;
        var repeated = new Item("3", "user", item.original);
        await Saved(await Send(client, second, 0, shared, repeated));
        Assert.Empty((await client.GetFromJsonAsync<ImportedMistake[]>($"{path}/cards"))!);
        var final = new Item("4", "assistant", item.original);
        await Saved(await Send(client, second, 2, final));
        await Saved(await Send(client, second, 0, shared, repeated, final));
        var expected = new ImportedMistake(item.id, 2);
        foreach (var route in new[] { $"{path}/mistakes", $"{path}/cards", "/api/cards" })
            Assert.Equal(expected, Assert.Single((await client.GetFromJsonAsync<ImportedMistake[]>(route))!));
    }

    [Fact]
    public async Task VocabularyOnlyUsesCompletedImportsAndDeduplicatesMatchingSentences()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var path = $"/api/courses/{course}/vocabulary";
        var id = Guid.NewGuid();
        (await client.PostAsJsonAsync(path, new { id, term = "check in", meaning = "зарегистрироваться" }))
            .EnsureSuccessStatusCode();
        var examples = $"{path}/{id}/examples";
        var import = (await Saved(await Start(client, course))).Id;
        const string example = "May I check in now?";
        await Saved(await Send(client, import, 0, First with { Text = example }));
        Assert.Empty((await client.GetFromJsonAsync<string[]>(examples))!);
        await Saved(await Send(client, import, 1, Last with { Text = "Try again. " + example }));
        Assert.Equal([example], (await client.GetFromJsonAsync<string[]>(examples))!);
    }

    [Fact]
    public async Task ConfirmedTaskUsesLastAssistantAndOnlyChangesLessonUntilNextTurn()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course, total: 3))).Id;
        var task = $"/api/imports/{id}/task";
        var conversations = $"/api/courses/{course}/conversations";
        var before = (await client.GetFromJsonAsync<Conversation[]>(conversations))!;
        var lesson = Assert.Single(before, c => c.Kind == "lesson");
        var earlier = new Item("0", "assistant", "Ask a question.");
        await Saved(await Send(client, id, 0, earlier, Last, First));
        var preview = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        Assert.Equal(course, preview.CourseId);
        Assert.Equal(lesson.LastTask, preview.CurrentTask);
        Assert.Equal(Last, preview.Source);

        var apply = new TaskRequest(preview.Version, "Practise a greeting.", Last.Id, true);
        var replies = await Task.WhenAll(client.PostAsJsonAsync(task, apply), client.PostAsJsonAsync(task, apply));
        Assert.All(replies, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        var updated = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        Assert.Equal(apply.Text, updated.CurrentTask);
        Assert.Equal(Last, updated.Source);
        Assert.NotEqual(preview.Version, updated.Version);
        var stale = await client.PostAsJsonAsync(task, apply with { Text = "Overwrite" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var after = (await client.GetFromJsonAsync<Conversation[]>(conversations))!;
        var expected = lesson with { LastTask = apply.Text, TaskImportId = id };
        Assert.Equal(before.Select(c => c == lesson ? expected : c), after);
        var open = await client.PostAsJsonAsync(conversations, new { kind = "lesson" });
        Assert.Equal(expected, await open.Content.ReadFromJsonAsync<Conversation>());

        var answer = new { clientMessageId = Guid.NewGuid(), text = "Hello!" };
        (await client.PostAsJsonAsync($"/api/conversations/{lesson.Id}/messages", answer)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(task, apply)).StatusCode);
        var current = (await client.GetFromJsonAsync<Conversation[]>(conversations))!;
        var next = Assert.Single(current, c => c.Id == lesson.Id);
        Assert.Null(next.TaskImportId);
        Assert.NotEqual(apply.Text, next.LastTask);
    }

    [Fact]
    public async Task TaskRequiresCompletedOwnedBranchAndConfirmedValidSource()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        var task = $"/api/imports/{id}/task";
        var request = new TaskRequest("old", "Practise", Last.Id, true);
        await Saved(await Send(client, id, 0, First));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(task)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(task, request)).StatusCode);
        await Saved(await Send(client, id, 1, Last));
        var preview = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        request = request with { Version = preview.Version };
        foreach (var bad in new[]
        {
            request with { Confirmed = false }, request with { Text = " " }, request with { Text = "a\0b" },
            request with { Text = new string('x', 4001) }, request with { SourceId = "" }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(task, bad)).StatusCode);
        var wrong = await client.PostAsJsonAsync(task, request with { SourceId = First.Id });
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);

        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(task)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(task, request)).StatusCode);
        var userOnly = (await Saved(await Start(client, course, "user", total: 1))).Id;
        await Saved(await Send(client, userOnly, 0, First));
        var path = $"/api/imports/{userOnly}/task";
        var empty = (await client.GetFromJsonAsync<TaskPreview>(path))!;
        Assert.Null(empty.Source);
        var noSource = await client.PostAsJsonAsync(path, request with { Version = empty.Version });
        Assert.Equal(HttpStatusCode.Conflict, noSource.StatusCode);
        Assert.Equal(preview, await client.GetFromJsonAsync<TaskPreview>(task));
    }

    [Fact]
    public async Task RevisedSourceRequiresNewPreviewAndCannotReplaceConfirmedText()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var id = (await Saved(await Start(client, await CourseId(client)))).Id;
        var task = $"/api/imports/{id}/task";
        await Saved(await Send(client, id, 0, First, Last));
        var preview = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        var request = new TaskRequest(preview.Version, new string('x', 4000), Last.Id, true);
        var revised = Last with { Text = "Ask for directions." };
        await Saved(await Send(client, id, 1, revised));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(task, request)).StatusCode);
        var next = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        Assert.Equal(revised, next.Source);
        Assert.Equal(preview.CurrentTask, next.CurrentTask);
        var result = await client.PostAsJsonAsync(task, request with { Version = next.Version });
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        await Saved(await Send(client, id, 1, Last));
        var updated = (await client.GetFromJsonAsync<TaskPreview>(task))!;
        Assert.Equal(request.Text, updated.CurrentTask);
        Assert.Equal(Last, updated.Source);
    }

    [Fact]
    public async Task RetryResumesWithoutDuplicatesAndHidesPartialHistory()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        Assert.Equal(HttpStatusCode.Conflict, (await Send(client, id, 1, Last)).StatusCode);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            Assert.Equal(1, (await Saved(await Send(client, id, 0, First))).NextOffset)));
        Assert.Empty((await client.GetFromJsonAsync<CourseView[]>("/api/imports"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/imports/{id}")).StatusCode);
        Assert.Equal(new Progress(id, 1), await Saved(await Start(client, course)));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(client, id, 1, First)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(client, id, 0, Last)).StatusCode);
        Assert.Equal(2, (await Saved(await Send(client, id, 1, Last))).NextOffset);
        await Saved(await Send(client, id, 0, First, Last));
        Assert.Equal(id, Assert.Single((await client.GetFromJsonAsync<CourseView[]>("/api/imports"))!).Id);
        Assert.Equal([First, Last], (await client.GetFromJsonAsync<Page>($"/api/imports/{id}"))!.Messages);
    }

    [Fact]
    public async Task SharedPrefixPreservesManualEditsAndKeepsAnswersSeparate()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        await Saved(await Send(client, id, 0, First, Last));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        (await db.ImportedMessages.SingleAsync(m => m.ExternalMessageId == First.Id)).Text = "Manual edit";
        await db.SaveChangesAsync();
        var other = (await Saved(await Start(client, course, "b"))).Id;
        var alternative = new Item("3", "assistant", "Hi");
        await Saved(await Send(client, other, 0, First with { Text = "Revised" }, alternative));
        var updated = Last with { Text = "Welcome" };
        await Saved(await Send(client, id, 0, First, updated));
        Assert.Equal(3, await db.ImportedMessages.CountAsync());
        var edit = First with { Text = "Manual edit" };
        Assert.Equal([edit, updated], (await client.GetFromJsonAsync<Page>($"/api/imports/{id}"))!.Messages);
        Assert.Equal([edit, alternative], (await client.GetFromJsonAsync<Page>($"/api/imports/{other}"))!.Messages);
    }

    [Fact]
    public async Task RequiresConfirmationValidatesBatchesAndIsolatesOwners()
    {
        await using var app = database.CreateApp();
        await using var other = database.CreateApp();
        using var client = app.CreateClient();
        using var stranger = other.CreateClient();
        var course = await CourseId(client);
        Assert.Equal(HttpStatusCode.NotFound, (await Start(stranger, course)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Start(client, course, incomplete: true)).StatusCode);
        var id = (await Saved(await Start(client, course, incomplete: true, confirmedIncomplete: true))).Id;
        Assert.Equal(HttpStatusCode.NotFound, (await Send(stranger, id, 0, First)).StatusCode);
        foreach (var bad in new[] { First with { Role = "system" }, First with { Text = " " }, First with { Id = "" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, id, 0, bad)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, id, 0, Enumerable.Repeat(First, 51).ToArray())).StatusCode);
        await Saved(await Send(client, id, 0, First, Last));
        Assert.Empty((await stranger.GetFromJsonAsync<CourseView[]>("/api/imports"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/imports/{id}")).StatusCode);
    }
}
