using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class ImportTests
{
    private record SelectedSource(string SourceId, string Kind, string Quote);
    private record MethodSource(Guid ImportId, int Position, string SourceId, string Kind, string Role, string Quote);
    private record SourcedProfile(string Method, MethodSource[] Sources);

    [Fact]
    public async Task ConfirmedSourcesSurviveReplayAndOnlyUnchangedLinesKeepTheirAttribution()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var settings = $"/api/courses/{course}/profile";
        var id = (await Saved(await Start(client, course))).Id;
        var rule = new SelectedSource(First.Id, "correction", "Исправляй одну ошибку.");
        var topic = new SelectedSource(Last.Id, "topic", "Topic: travel");
        await Saved(await Send(client, id, 0, First with { Text = rule.Quote },
            Last with { Text = $"Hello!\n{topic.Quote}" }));
        var path = $"/api/imports/{id}/method";
        var preview = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        var method = $"{rule.Quote}\r\n{topic.Quote}";
        var request = new { method, preview.Version, confirmed = true, sources = new[] { rule, topic } };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(path, request)).StatusCode);

        var saved = (await client.GetFromJsonAsync<SourcedProfile>(settings))!;
        Assert.Equal(method, saved.Method);
        var original = new MethodSource(id, 1, First.Id, rule.Kind, First.Role, rule.Quote);
        Assert.Equal([original, new MethodSource(id, 2, Last.Id, topic.Kind, Last.Role, topic.Quote)], saved.Sources);
        var note = await client.PatchAsJsonAsync(settings, new { note = "Weekends" });
        Assert.Equal(saved.Sources, (await note.Content.ReadFromJsonAsync<SourcedProfile>())!.Sources);

        var edit = new { method = $"{topic.Quote} by train\n{rule.Quote}" };
        var updated = await client.PatchAsJsonAsync(settings, edit);
        Assert.Equal(original, Assert.Single((await updated.Content.ReadFromJsonAsync<SourcedProfile>())!.Sources));
        var current = (await client.GetFromJsonAsync<SourcedProfile>(settings))!;
        Assert.Equal(edit.method, current.Method);
        Assert.Equal(original, Assert.Single(current.Sources));
    }

    [Fact]
    public async Task MethodRejectsSourcesOutsideBranchEvidenceOrWithoutAnExactLine()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        var branch = (await Saved(await Start(client, course, "alternative"))).Id;
        var source = new SelectedSource(Last.Id, "topic", "Topic: travel");
        var message = Last with { Text = source.Quote };
        await Saved(await Send(client, id, 0, First, message));
        await Saved(await Send(client, branch, 0, First, message with { Id = "other" }));
        var path = $"/api/imports/{id}/method";
        var preview = (await client.GetFromJsonAsync<MethodPreview>(path))!;
        foreach (var (method, invalid) in new[]
        {
            (source.Quote, source with { SourceId = "other" }),
            (source.Quote, source with { Kind = "next" }),
            (First.Text, new SelectedSource(First.Id, "topic", First.Text)),
            ("Topic: food", source with { Quote = "Topic: food" }),
            ($"New {source.Quote}", source)
        })
        {
            var request = new { method, preview.Version, confirmed = true, sources = new[] { invalid } };
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, request)).StatusCode);
        }
        Assert.Equal(preview, await client.GetFromJsonAsync<MethodPreview>(path));
        Assert.Empty((await client.GetFromJsonAsync<SourcedProfile>($"/api/courses/{course}/profile"))!.Sources);
    }

    [Fact]
    public async Task SourceReturnsFullMessageAtOneBasedPositionOnlyToOwner()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var id = (await Saved(await Start(client, await CourseId(client)))).Id;
        var message = Last with { Text = "Hello!\nTopic: travel\nHow do you travel?" };
        await Saved(await Send(client, id, 0, First, message));
        var path = $"/api/imports/{id}/source/2";
        Assert.Equal(message, await client.GetFromJsonAsync<Item>(path));
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
    }
}
