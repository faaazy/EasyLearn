using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using EasyLearn.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace EasyLearn.Tests;

public sealed class CourseBackupTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string CheckPath = "/api/courses/backup/check";
    private const int SizeLimit = 20 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    private record CourseView(Guid Id, string Title);
    private record Import(Guid Id);
    private record Preview(string Version);
    private record Summary(string Title, int Conversations, int Messages, int ImportedMessages, int Words,
        int Mistakes, int Cards, int Reviews, int Batches, int Marks);

    private static async Task<CourseView> Course(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<CourseView[]>("/api/courses"))!);

    private static string Hash(string data) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)));

    private static async Task<byte[]> Export(HttpClient client, Guid course)
    {
        using var response = await client.GetAsync($"/api/courses/{course}/backup");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var attachment = response.Content.Headers.ContentDisposition;
        Assert.NotNull(attachment);
        Assert.Equal("attachment", attachment.DispositionType);
        Assert.Equal($"easylearn-{course}.json", attachment.FileNameStar ?? attachment.FileName?.Trim('"'));
        var file = await response.Content.ReadAsByteArrayAsync();
        using var json = JsonDocument.Parse(file);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        var data = root.GetProperty("data");
        Assert.Equal(course, data.GetProperty("course").GetProperty("id").GetGuid());
        Assert.Equal(Hash(data.GetRawText()), root.GetProperty("sha256").GetString(), ignoreCase: true);
        return file;
    }

    private static async Task<HttpResponseMessage> Check(HttpClient client, byte[] file,
        HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var body = new ByteArrayContent(file);
        body.Headers.ContentType = new("application/json");
        var response = await client.PostAsync(CheckPath, body);
        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return response;
    }

    [Fact]
    public async Task ProductionRequiresSignInForDownloadAndCheckBeforeReadingTheFile()
    {
        await using var app = database.CreateApp(environment: "Production");
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Owner-Id", Guid.NewGuid().ToString());
        using var download = await client.GetAsync($"/api/courses/{Guid.NewGuid()}/backup");
        Assert.Equal(HttpStatusCode.Unauthorized, download.StatusCode);
        Assert.True(download.Headers.CacheControl?.NoStore);
        using var check = await Check(client, [], HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ExportContainsOnlyTheSelectedCourseAndIsUnavailableToOtherOwners()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var first = await Course(client);
        await AddProgress(client, first.Id);
        using var response = await client.PostAsJsonAsync("/api/courses",
            new { title = "Second course", studyLanguage = "en", explanationLanguage = "en", clientRequestId = Guid.NewGuid() });
        var second = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CourseView>())!;
        var file = await Export(client, second.Id);
        var text = Encoding.UTF8.GetString(file);
        Assert.DoesNotContain(first.Id.ToString(), text);
        Assert.DoesNotContain(first.Title, text);
        Assert.DoesNotContain("ticket", text);
        using var checkedFile = await Check(client, file);
        Assert.Equal(new Summary(second.Title, 3, 0, 0, 0, 0, 0, 0, 0, 0),
            await checkedFile.Content.ReadFromJsonAsync<Summary>());

        await using var other = database.CreateApp();
        using var stranger = other.CreateClient();
        using var denied = await stranger.GetAsync($"/api/courses/{second.Id}/backup");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.True(denied.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain(second.Title, await denied.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CheckRejectsUnknownFormatsAndCorruptionWithoutEchoingTheContents()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await Course(client);
        var file = await Export(client, course.Id);
        var json = Encoding.UTF8.GetString(file);
        using var wrongType = await client.PostAsync(CheckPath, new StringContent(json));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        using var empty = await Check(client, [], HttpStatusCode.BadRequest);
        using var truncated = await Check(client, file[..^1], HttpStatusCode.BadRequest);
        using var future = await Check(client, Encoding.UTF8.GetBytes(json.Replace("\"version\":1,\"data\"", "\"version\":2,\"data\"")),
            HttpStatusCode.BadRequest);
        using var duplicate = await Check(client, Encoding.UTF8.GetBytes(json.Insert(1, "\"version\":1,")),
            HttpStatusCode.BadRequest);

        const string privateText = "Private title sent in a damaged backup";
        var damaged = Encoding.UTF8.GetBytes(json.Replace(course.Title, privateText));
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        using var english = await Check(client, damaged, HttpStatusCode.BadRequest);
        var error = await english.Content.ReadAsStringAsync();
        Assert.DoesNotContain(privateText, error);
        Assert.Contains("backup", error);
        client.DefaultRequestHeaders.AcceptLanguage.Clear();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru");
        using var russian = await Check(client, damaged, HttpStatusCode.BadRequest);
        Assert.Contains("копи", await russian.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RecomputedChecksumCannotBypassSchemaOrRelationshipChecks()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await Course(client);
        await AddProgress(client, course.Id);
        await AddSources(client, course.Id);
        var file = await Export(client, course.Id);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var before = await Rows(db);
        var total = await db.Courses.IgnoreQueryFilters().CountAsync();

        // A no-op rewrite must preserve the exact bytes so an encoding change cannot mask a bad check.
        Assert.Equal(file, Rewrite(_ => { }));
        using var control = await Check(client, file);
        await Reject(d => d["course"]!["ownerId"] = db.OwnerId);
        await Reject(d => d["profile"]!["courseId"] = Guid.NewGuid());
        await Reject(d => d["profile"]!["methodSourcesJson"] = "not json");
        await Reject(d => d["words"]![0]!.AsObject().Remove("archived"));
        await Reject(d => d["words"]![0]!["version"] = 0);
        await Reject(d => d["messages"]![0] = null);
        await Reject(d => d["conversationStates"]![0]!["lastPosition"] = 100);
        await Reject(d => d["importEntries"]![0]!["externalMessageId"] = "missing");
        await Reject(d => d["cardRevisions"]![0]!["cardId"] = Guid.NewGuid());
        await Reject(d => d["reviewStates"]![0]!["stateJson"] = "{}");
        await Reject(d => d["reviewLogs"]![0]!["rating"] = 5);
        await Reject(d => d["reviewLogs"]!.AsArray().RemoveAt(0));
        await Reject(d => d["batchItems"]![0]!["vocabularyId"] = Guid.NewGuid());
        await Reject(d => d["batches"]![0]!["archivedCount"] = 3);

        Assert.Equal(total, await db.Courses.IgnoreQueryFilters().CountAsync());
        Assert.Equal(before, await Rows(db));

        byte[] Rewrite(Action<JsonNode> edit)
        {
            var data = JsonNode.Parse(file)!["data"]!;
            edit(data);
            // JsonNode treats UTC timestamps as strings and escapes the '+' that DateTimeOffset writes literally.
            var payload = data.ToJsonString(Json).Replace("\\u002B00:00\"", "+00:00\"");
            return Encoding.UTF8.GetBytes($$"""{"version":1,"data":{{payload}},"sha256":"{{Hash(payload)}}"}""");
        }

        async Task Reject(Action<JsonNode> edit)
        {
            using var response = await Check(client, Rewrite(edit), HttpStatusCode.BadRequest);
        }
    }

    private sealed class UnknownLength(byte[] bytes) : ByteArrayContent(bytes)
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task CheckEnforcesTheByteLimitWithOrWithoutContentLength()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var file = await Export(client, (await Course(client)).Id);
        var padded = new byte[SizeLimit + 1];
        file.CopyTo(padded, 0);
        Array.Fill(padded, (byte)' ', file.Length, padded.Length - file.Length);
        using var atLimit = await Check(client, padded[..SizeLimit]);
        using var tooLarge = await Check(client, padded, HttpStatusCode.RequestEntityTooLarge);
        using var stream = new UnknownLength(padded);
        stream.Headers.ContentType = new("application/json");
        using var streamed = await client.PostAsync(CheckPath, stream);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, streamed.StatusCode);
    }

    [Fact]
    public async Task OversizedCourseReturnsAnErrorInsteadOfATruncatedDownload()
    {
        await using var app = database.CreateApp();
        using var client = app.CreateClient();
        var course = await Course(client);
        var import = await StartImport(client, course.Id, "long", 200);
        // The backup stores both the source text and the editable copy.
        var text = new string('x', 53_000);
        for (var offset = 0; offset < 200; offset += 50)
        {
            var messages = Enumerable.Range(offset, 50).Select(i => new { id = i.ToString(), role = "user", text });
            using var response = await client.PostAsJsonAsync($"/api/imports/{import}/batches", new { offset, messages });
            response.EnsureSuccessStatusCode();
        }
        using var download = await client.GetAsync($"/api/courses/{course.Id}/backup");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, download.StatusCode);
        Assert.Null(download.Content.Headers.ContentDisposition);
        Assert.Equal("application/problem+json", download.Content.Headers.ContentType?.MediaType);
        Assert.True(download.Headers.CacheControl?.NoStore);
    }

    private static async Task<Guid> StartImport(HttpClient client, Guid course, string branchId, int total = 2)
    {
        var start = await client.PostAsJsonAsync($"/api/courses/{course}/imports",
            new { externalChatId = "travel", branchId, total });
        return (await start.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Import>())!.Id;
    }

    private static async Task AddSources(HttpClient client, Guid course)
    {
        var first = new { id = "u", role = "user", text = "Исправляй одну ошибку." };
        var next = new { id = "t", role = "assistant", text = "Ask for a ticket." };
        var id = await StartImport(client, course, "main");
        var path = $"/api/imports/{id}";
        (await client.PostAsJsonAsync($"{path}/batches", new { offset = 0, messages = new[] { first, next } }))
            .EnsureSuccessStatusCode();
        var preview = (await client.GetFromJsonAsync<Preview>($"{path}/method"))!;
        var sources = new[] { new { sourceId = first.id, kind = "correction", quote = first.text } };
        (await client.PostAsJsonAsync($"{path}/method",
            new { method = first.text, preview.Version, confirmed = true, sources })).EnsureSuccessStatusCode();
        var task = (await client.GetFromJsonAsync<Preview>($"{path}/task"))!;
        (await client.PostAsJsonAsync($"{path}/task",
            new { next.text, sourceId = next.id, task.Version, confirmed = true })).EnsureSuccessStatusCode();

        // A second branch has only reached the shared first message. Keep its resume offset.
        var partial = await StartImport(client, course, "partial");
        (await client.PostAsJsonAsync($"/api/imports/{partial}/batches", new { offset = 0, messages = new[] { first } }))
            .EnsureSuccessStatusCode();
    }

    private static async Task AddProgress(HttpClient client, Guid course)
    {
        var path = $"/api/courses/{course}";
        var first = new { id = Guid.NewGuid(), term = "train", meaning = "поезд" };
        var second = new { id = Guid.NewGuid(), term = "ticket", meaning = "билет" };
        var words = new[] { first, second };
        foreach (var word in words)
            (await client.PostAsJsonAsync($"{path}/vocabulary", word)).EnsureSuccessStatusCode();
        var batch = new { id = Guid.NewGuid(), items = words.Select(w => new { w.id, version = 1 }) };
        (await client.PostAsJsonAsync($"{path}/cards/batches", batch)).EnsureSuccessStatusCode();
        var cards = (await client.GetFromJsonAsync<Flashcard[]>($"{path}/cards"))!;
        var edited = Assert.Single(cards, c => c.Back == first.term);
        (await client.PutAsJsonAsync($"{path}/cards/{edited.Id}",
            new { front = "электричка", edited.Back, edited.Version, archived = false })).EnsureSuccessStatusCode();
        var archived = Assert.Single(cards, c => c.Back == second.term);
        for (var reviewVersion = 0; reviewVersion < 2; reviewVersion++)
            (await client.PostAsJsonAsync($"{path}/cards/{archived.Id}/reviews",
                new { eventId = Guid.NewGuid(), rating = 3, cardVersion = 1, reviewVersion })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"{path}/cards/batches/{batch.id}/undo", new { })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task TrialRestoresTheSavedCourseInPostgresThenRollsBackWithoutChangingNewerWork()
    {
        var observer = new TrialObserver();
        await using var server = database.CreateApp();
        await using var app = server.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<LearningDb>(options => options.AddInterceptors(observer))));
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var course = await Course(client);
        var courseId = course.Id;
        var path = $"/api/courses/{courseId}";
        await AddSources(client, courseId);
        await AddProgress(client, courseId);
        var branch = await db.Conversations.SingleAsync(c => c.Kind == "grammar");
        var mistake = new { id = Guid.NewGuid(), original = "I goed home.", correction = "I went home." };
        (await client.PostAsJsonAsync($"{path}/mistakes", mistake)).EnsureSuccessStatusCode();
        for (var i = 0; i < 2; i++)
            (await client.PostAsJsonAsync($"/api/conversations/{branch.Id}/messages",
                new { clientMessageId = Guid.NewGuid(), text = mistake.original })).EnsureSuccessStatusCode();
        // The schedule of a derived mistake card exists before its first text edit.
        (await client.PostAsJsonAsync($"{path}/cards/{mistake.id}/reviews",
            new { eventId = Guid.NewGuid(), rating = 4, cardVersion = 1, reviewVersion = 0 })).EnsureSuccessStatusCode();
        (await client.PatchAsJsonAsync("/api/activity", new { type = "recent", courseId, branch.Kind }))
            .EnsureSuccessStatusCode();
        (await client.PatchAsJsonAsync("/api/activity", new { type = "cover", courseId, cover = "lake", version = 0 }))
            .EnsureSuccessStatusCode();
        (await client.PatchAsJsonAsync("/api/activity",
            new { type = "mark", courseId, day = "2024-02-29", branch.Kind, done = true, version = 1 }))
            .EnsureSuccessStatusCode();
        var state = await db.ConversationStates.SingleAsync(s => s.ConversationId == branch.Id);
        var attempt = Guid.NewGuid();
        state.AttemptId = attempt;
        state.AttemptExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
        await db.SaveChangesAsync();

        var saved = await Rows(db);
        var file = await Export(client, courseId);
        var text = Encoding.UTF8.GetString(file);
        foreach (var excluded in new[] { db.OwnerId.ToString(), "ownerId", "recentConversationId", "local-demo",
                     "costUsd", "attemptId", "attemptExpiresAt", attempt.ToString() })
            Assert.DoesNotContain(excluded, text, StringComparison.OrdinalIgnoreCase);
        const string note = "Edited after export";
        (await client.PatchAsJsonAsync($"{path}/profile", new { note })).EnsureSuccessStatusCode();
        var current = await Rows(db);
        var total = await db.Courses.IgnoreQueryFilters().CountAsync();
        using var response = await Check(client, file);
        Assert.Equal(new Summary(course.Title, 3, 9, 2, 2, 1, 2, 3, 1, 1),
            await response.Content.ReadFromJsonAsync<Summary>());
        Assert.NotEqual(db.OwnerId, observer.Owner);
        Assert.Equal(saved, observer.Restored);
        Assert.Equal(total, await db.Courses.IgnoreQueryFilters().CountAsync());
        Assert.Equal(current, await Rows(db));
        Assert.Equal(attempt, (await db.ConversationStates.AsNoTracking()
            .SingleAsync(s => s.ConversationId == branch.Id)).AttemptId);
        Assert.Equal(2, await db.AiUsageLogs.CountAsync());
        Assert.Equal(branch.Id, (await db.OwnerActivities.SingleAsync()).RecentConversationId);
    }

    // Read the database independently of the backup serializer, including IDs, versions and timestamps.
    private static async Task<string[]> Rows(LearningDb db)
    {
        var rows = new List<string>();
        await Add(db.Courses);
        await Add(db.LearningProfiles);
        await Add(db.CourseCovers);
        await Add(db.ActivityMarks);
        await Add(db.Conversations);
        await Add(db.ConversationStates);
        await Add(db.Messages);
        await Add(db.ChatImports);
        await Add(db.ImportEntries);
        await Add(db.ImportedMessages);
        await Add(db.VocabularyItems);
        await Add(db.LearnerErrors);
        await Add(db.Flashcards);
        await Add(db.CardRevisions);
        await Add(db.ReviewStates);
        await Add(db.ReviewLogs);
        await Add(db.CardBatches);
        await Add(db.CardBatchItems);
        return rows.Order(StringComparer.Ordinal).ToArray();

        async Task Add<T>(DbSet<T> set) where T : OwnedRow
        {
            foreach (var row in await set.AsNoTracking().ToListAsync())
            {
                row.OwnerId = Guid.Empty;
                if (row is ConversationState state) (state.AttemptId, state.AttemptExpiresAt) = (null, null);
                rows.Add(JsonSerializer.Serialize(row));
            }
        }
    }

    private sealed class TrialObserver : DbTransactionInterceptor
    {
        public Guid Owner { get; private set; }
        public string[] Restored { get; private set; } = [];

        public override async ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var db = (LearningDb)eventData.Context!;
            Owner = db.OwnerId;
            Restored = await Rows(db);
            return result;
        }
    }
}
