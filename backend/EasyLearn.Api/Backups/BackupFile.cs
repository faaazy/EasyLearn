using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Backups;

internal static class BackupFile
{
    internal const int Limit = 20 * 1024 * 1024;
    internal sealed class TooLarge : Exception;
    internal sealed record Export(ReadOnlyMemory<byte> Bytes, string Sha256);
    private sealed record Envelope(int Version, JsonElement Data, string Sha256);

    // Explicit v1 field list in both directions. Adding a column or a navigation to an
    // entity must never silently expose it or make it writable from an uploaded file.
    private static readonly Dictionary<Type, string[]> Fields = new()
    {
        [typeof(Course)] = ["id", "clientRequestId", "title", "studyLanguage", "explanationLanguage"],
        [typeof(LearningProfile)] = ["courseId", "method", "methodSourcesJson", "note"],
        [typeof(CourseCover)] = ["courseId", "cover"],
        [typeof(Conversation)] = ["id", "courseId", "kind"],
        [typeof(ConversationState)] = ["conversationId", "lastTask", "taskImportId", "lastPosition"],
        [typeof(Message)] = ["id", "conversationId", "position", "role", "text", "clientMessageId"],
        [typeof(ActivityMark)] = ["conversationId", "day"],
        [typeof(ChatImport)] = ["id", "courseId", "externalChatId", "branchId", "total", "nextOffset", "incomplete"],
        [typeof(ImportedMessage)] = ["courseId", "externalChatId", "externalMessageId", "role", "text", "sourceText"],
        [typeof(ImportEntry)] = ["courseId", "importId", "position", "externalChatId", "externalMessageId"],
        [typeof(VocabularyItem)] = ["courseId", "id", "term", "meaning", "context", "archived"],
        [typeof(LearnerError)] = ["courseId", "id", "original", "correction", "explanation", "occurrences", "context", "archived"],
        [typeof(Flashcard)] = ["courseId", "id", "front", "back", "context", "archived"],
        [typeof(CardRevision)] = ["courseId", "cardId", "front", "back", "context"],
        [typeof(ReviewState)] = ["courseId", "cardId", "stateJson", "dueAt", "algorithm"],
        [typeof(ReviewLog)] = ["courseId", "eventId", "cardId", "rating", "cardVersion", "reviewVersion", "reviewedAt", "dueAt", "algorithm"],
        [typeof(CardBatch)] = ["courseId", "id", "undoneAt", "archivedCount"],
        [typeof(CardBatchItem)] = ["courseId", "batchId", "vocabularyId", "vocabularyVersion", "cardId"]
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { UseBackupFields } },
        MaxDepth = 6
    };

    private static void UseBackupFields(JsonTypeInfo info)
    {
        if (!typeof(OwnedRow).IsAssignableFrom(info.Type)) return;
        var fields = Fields[info.Type];
        foreach (var property in info.Properties.ToArray())
        {
            if (property.Name is "version" or "createdAt" or "updatedAt" || fields.Contains(property.Name))
                property.IsRequired = true;
            else
                info.Properties.Remove(property);
        }
        if (info.Properties.Count != fields.Length + 3)
            throw new InvalidOperationException($"Backup fields no longer match {info.Type.Name}.");
    }

    private static string Checksum(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static (BackupData Data, string Sha256) Read(ReadOnlySpan<byte> bytes)
    {
        var file = JsonSerializer.Deserialize<Envelope>(bytes, Json);
        if (file is not { Version: 1, Data.ValueKind: JsonValueKind.Object } ||
            file.Sha256 != Checksum(JsonMarshal.GetRawUtf8Value(file.Data)))
            throw new JsonException();

        var data = file.Data.Deserialize<BackupData>(Json) ?? throw new JsonException();
        data.Validate();
        return (data, file.Sha256);
    }

    // Stream each query into the bounded download, without tracking or buffering the entire course.
    // Stable ordering also allows an exact read-back check in the restore transaction.
    internal static async Task<Export?> Write(LearningDb db, Guid id, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (course == null) return null;
        var conversations = db.Conversations.Where(c => c.CourseId == id);
        var ids = conversations.Select(c => c.Id);
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) });
        writer.WriteStartObject();
        writer.WriteNumber("version", 1);
        writer.WritePropertyName("data");
        writer.Flush();
        var start = buffer.WrittenCount;
        writer.WriteStartObject();
        writer.WritePropertyName("course");
        JsonSerializer.Serialize(writer, course, Json);
        writer.WritePropertyName("profile");
        JsonSerializer.Serialize(writer, await db.LearningProfiles.AsNoTracking().SingleAsync(p => p.CourseId == id, ct), Json);
        writer.WritePropertyName("cover");
        JsonSerializer.Serialize(writer, await db.CourseCovers.AsNoTracking().SingleOrDefaultAsync(c => c.CourseId == id, ct), Json);
        await Many("conversations", conversations.OrderBy(c => c.Id));
        await Many("conversationStates", db.ConversationStates.Where(s => ids.Contains(s.ConversationId)).OrderBy(s => s.ConversationId));
        await Many("messages", db.Messages.Where(m => ids.Contains(m.ConversationId)).OrderBy(m => m.ConversationId).ThenBy(m => m.Position));
        await Many("marks", db.ActivityMarks.Where(m => ids.Contains(m.ConversationId)).OrderBy(m => m.ConversationId).ThenBy(m => m.Day));
        await Many("imports", db.ChatImports.Where(i => i.CourseId == id).OrderBy(i => i.Id));
        await Many("importedMessages", db.ImportedMessages.Where(m => m.CourseId == id).OrderBy(m => m.ExternalChatId).ThenBy(m => m.ExternalMessageId));
        await Many("importEntries", db.ImportEntries.Where(e => e.CourseId == id).OrderBy(e => e.ImportId).ThenBy(e => e.Position));
        await Many("words", db.VocabularyItems.Where(w => w.CourseId == id).OrderBy(w => w.Id));
        await Many("mistakes", db.LearnerErrors.Where(m => m.CourseId == id).OrderBy(m => m.Id));
        await Many("cards", db.Flashcards.Where(c => c.CourseId == id).OrderBy(c => c.Id));
        await Many("cardRevisions", db.CardRevisions.Where(r => r.CourseId == id).OrderBy(r => r.CardId).ThenBy(r => r.Version));
        await Many("reviewStates", db.ReviewStates.Where(s => s.CourseId == id).OrderBy(s => s.CardId));
        await Many("reviewLogs", db.ReviewLogs.Where(r => r.CourseId == id).OrderBy(r => r.CardId).ThenBy(r => r.ReviewVersion));
        await Many("batches", db.CardBatches.Where(b => b.CourseId == id).OrderBy(b => b.Id));
        await Many("batchItems", db.CardBatchItems.Where(i => i.CourseId == id).OrderBy(i => i.VocabularyId));
        writer.WriteEndObject();
        writer.Flush();
        var sha256 = Checksum(buffer.WrittenSpan[start..]);
        writer.WriteString("sha256", sha256);
        writer.WriteEndObject();
        writer.Flush();
        if (buffer.WrittenCount > Limit) throw new TooLarge();
        return new(buffer.WrittenMemory, sha256);

        async Task Many<T>(string name, IQueryable<T> query) where T : OwnedRow
        {
            writer.WriteStartArray(name);
            await foreach (var row in query.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct))
            {
                JsonSerializer.Serialize(writer, row, Json);
                if (writer.BytesCommitted + writer.BytesPending > Limit) throw new TooLarge();
            }
            writer.WriteEndArray();
        }
    }
}
