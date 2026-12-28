using System.Net;
using System.Net.Http.Json;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

public sealed class ImportTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private record CourseView(Guid Id);
    private record Progress(Guid Id, int NextOffset);
    private record Item(string Id, string Role, string Text);
    private record Page(Item[] Messages, int? Before);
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
