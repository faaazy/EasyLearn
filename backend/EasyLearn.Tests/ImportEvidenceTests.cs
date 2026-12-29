using System.Net;
using System.Net.Http.Json;

namespace EasyLearn.Tests;

public sealed partial class ImportTests
{
    private record EvidenceItem(string SourceId, int Position, string Role, string Kind, string Quote);
    private record Evidence(int Scanned, int Total, EvidenceItem[] Items);

    [Fact]
    public async Task EvidenceQuotesOnlyExplicitLinesWithOriginalSourceRoleAndPosition()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var settings = $"/api/courses/{course}/profile";
        var profile = await client.GetFromJsonAsync<Profile>(settings);
        var id = (await Saved(await Start(client, course, total: 4))).Id;
        await Saved(await Send(client, id, 0,
            new Item("u1", "user", "Привет!\r\nДавай разыграем бронирование номера.\r\nИсправляй только одну ошибку."),
            new Item("t1", "assistant", "Тема: гостиница\nСлова: room, reservation"),
            new Item("u2", "user", "I want book a room."),
            new Item("t2", "assistant", "Ошибка: want book → want to book.\nДальше: уточни дату заезда.")));

        var evidence = (await client.GetFromJsonAsync<Evidence>($"/api/imports/{id}/evidence"))!;
        Assert.Equal(4, evidence.Scanned);
        Assert.Equal(4, evidence.Total);
        EvidenceItem[] expected =
        [
            new("u1", 1, "user", "structure", "Давай разыграем бронирование номера."),
            new("u1", 1, "user", "correction", "Исправляй только одну ошибку."),
            new("t1", 2, "assistant", "topic", "Тема: гостиница"),
            new("t1", 2, "assistant", "vocabulary", "Слова: room, reservation"),
            new("t2", 4, "assistant", "mistake", "Ошибка: want book → want to book."),
            new("t2", 4, "assistant", "next", "Дальше: уточни дату заезда.")
        ];
        Assert.Equal(expected, evidence.Items);
        Assert.Equal(profile, await client.GetFromJsonAsync<Profile>(settings));
    }

    [Fact]
    public async Task EvidenceScansOnlyLastEightyMessagesKeepingAbsolutePositions()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var id = (await Saved(await Start(client, await CourseId(client), total: 81))).Id;
        var messages = Enumerable.Range(1, 81).Select(i => new Item($"m{i}", "assistant", "Hello.")).ToArray();
        messages[0] = messages[0] with { Text = "Слова: excluded" };
        messages[1] = messages[1] with { Text = "Тема: аэропорт" };
        messages[^1] = messages[^1] with { Text = "Дальше: купи билет." };
        await Saved(await Send(client, id, 0, messages[..50]));
        await Saved(await Send(client, id, 50, messages[50..]));

        var evidence = (await client.GetFromJsonAsync<Evidence>($"/api/imports/{id}/evidence"))!;
        Assert.Equal(80, evidence.Scanned);
        Assert.Equal(81, evidence.Total);
        Assert.Equal([
            new EvidenceItem("m2", 2, "assistant", "topic", messages[1].Text),
            new EvidenceItem("m81", 81, "assistant", "next", messages[^1].Text)
        ], evidence.Items);
    }

    [Fact]
    public async Task EvidenceRequiresCompletedOwnedBranchAndDoesNotInferMissingRules()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await CourseId(client);
        var id = (await Saved(await Start(client, course))).Id;
        var path = $"/api/imports/{id}/evidence";
        await Saved(await Send(client, id, 0, First));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        await Saved(await Send(client, id, 1, Last with { Text = "Тема: транспорт" }));
        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);

        var branch = (await Saved(await Start(client, course, "alternative"))).Id;
        await Saved(await Send(client, branch, 0, First, new Item("3", "assistant", "How do you travel?")));
        var alternative = (await client.GetFromJsonAsync<Evidence>($"/api/imports/{branch}/evidence"))!;
        Assert.Empty(alternative.Items);
        var original = (await client.GetFromJsonAsync<Evidence>(path))!;
        Assert.Equal(new EvidenceItem(Last.Id, 2, Last.Role, "topic", "Тема: транспорт"), Assert.Single(original.Items));
    }
}
