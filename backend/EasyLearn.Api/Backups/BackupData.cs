using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using EasyLearn.Api.Data;

namespace EasyLearn.Api.Backups;

internal sealed record BackupData(Course Course, LearningProfile Profile, CourseCover? Cover,
    Conversation[] Conversations, ConversationState[] ConversationStates, Message[] Messages, ActivityMark[] Marks,
    ChatImport[] Imports, ImportedMessage[] ImportedMessages, ImportEntry[] ImportEntries,
    VocabularyItem[] Words, LearnerError[] Mistakes, Flashcard[] Cards, CardRevision[] CardRevisions,
    ReviewState[] ReviewStates, ReviewLog[] ReviewLogs, CardBatch[] Batches, CardBatchItem[] BatchItems)
{
    // A parent must already exist when its children cross a SaveChanges batch boundary.
    internal IEnumerable<OwnedRow> Rows()
    {
        yield return Course;
        yield return Profile;
        if (Cover != null) yield return Cover;
        OwnedRow[][] groups = [Conversations, Imports, ConversationStates, Messages, Marks, ImportedMessages,
            ImportEntries, Words, Mistakes, Cards, CardRevisions, ReviewStates, ReviewLogs, Batches, BatchItems];
        foreach (var group in groups)
            foreach (var row in group)
                yield return row;
    }

    internal void Validate()
    {
        // Strict deserialization covers fields and constructor arguments, but permits null array elements.
        foreach (var row in Rows())
            Require(row is { Version: > 0 and < long.MaxValue } && Utc(row.CreatedAt) && Utc(row.UpdatedAt));
        Require(Course.Id != Guid.Empty && Course.ClientRequestId != Guid.Empty && Text(Course.Title, 120)
            && Course.StudyLanguage == "en" && Course.ExplanationLanguage is "ru" or "en");
        Require(Profile.CourseId == Course.Id && Field(Profile.Method, 2000) && Field(Profile.Note, 4000));
        Require(Cover == null || Cover.CourseId == Course.Id && Cover.Cover is "lake" or "london");
        ValidateConversations();
        ValidateImports();
        ValidateCards();
    }

    private void ValidateConversations()
    {
        var conversations = Index(Conversations, c => c.Id);
        Require(Conversations.Length == Conversation.Kinds.Length &&
            Conversation.Kinds.ToHashSet().SetEquals(Conversations.Select(c => c.Kind)));
        Require(Conversations.All(c => c.CourseId == Course.Id && c.Id != Guid.Empty));
        var states = Index(ConversationStates, s => s.ConversationId);
        Require(states.Count == conversations.Count && states.Keys.All(conversations.ContainsKey));
        Index(Marks, m => (m.ConversationId, m.Day));
        Require(Marks.All(m => conversations.ContainsKey(m.ConversationId)));

        Index(Messages, m => m.Id);
        var positions = new Dictionary<Guid, long>();
        var requests = new HashSet<(Guid, Guid)>();
        foreach (var message in Messages)
        {
            var id = message.ConversationId;
            Require(message.Id != Guid.Empty && states.ContainsKey(id) && Text(message.Text, 4000));
            Require(message.Position == positions.GetValueOrDefault(id) + 1);
            positions[id] = message.Position;
            Require(message.ClientMessageId is Guid request
                ? message.Role == "user" && request != Guid.Empty && requests.Add((id, request))
                : message.Role == "demo");
        }
        foreach (var state in ConversationStates)
            Require(state.LastPosition == positions.GetValueOrDefault(state.ConversationId) &&
                (state.LastTask == null || Text(state.LastTask, 4000)));
    }

    private void ValidateImports()
    {
        var imports = Index(Imports, i => i.Id);
        Index(Imports, i => (i.ExternalChatId, i.BranchId));
        foreach (var import in Imports)
            Require(import.CourseId == Course.Id && import.Id != Guid.Empty && Text(import.ExternalChatId, 128)
                && Text(import.BranchId, 128) && import.Total is >= 1 and <= 50000
                && import.NextOffset >= 0 && import.NextOffset <= import.Total);

        var messages = Index(ImportedMessages, m => (m.ExternalChatId, m.ExternalMessageId));
        foreach (var message in ImportedMessages)
            Require(message.CourseId == Course.Id && Text(message.ExternalChatId, 128) && Text(message.ExternalMessageId, 128)
                && message.Role is "user" or "assistant" && Text(message.Text, 64000) && Text(message.SourceText, 64000));

        var entries = Index(ImportEntries, e => (e.ImportId, e.Position));
        Index(ImportEntries, e => (e.ImportId, e.ExternalMessageId));
        var used = new HashSet<(string, string)>();
        var teachers = new HashSet<Guid>();
        foreach (var entry in ImportEntries)
        {
            Require(imports.TryGetValue(entry.ImportId, out var import) && entry.CourseId == Course.Id
                && entry.ExternalChatId == import.ExternalChatId && entry.Position >= 0 && entry.Position < import.NextOffset);
            var key = (entry.ExternalChatId, entry.ExternalMessageId);
            Require(messages.TryGetValue(key, out var message));
            used.Add(key);
            if (message.Role == "assistant") teachers.Add(entry.ImportId);
        }
        // Unique positions within each saved prefix plus equal totals rule out a missing page.
        Require(Imports.Sum(i => (long)i.NextOffset) == entries.Count && used.Count == messages.Count);
        bool Completed(Guid id) => imports.TryGetValue(id, out var import) && import.Total == import.NextOffset;
        foreach (var state in ConversationStates)
            if (state.TaskImportId is Guid id)
                Require(state.LastTask != null && Completed(id) && teachers.Contains(id) &&
                    Conversations.Any(c => c.Id == state.ConversationId && c.Kind == "lesson"));

        // Saved quotes refer to one-based positions. A later import can change the original text.
        var sources = JsonSerializer.Deserialize<MethodSource[]>(Profile.MethodSourcesJson, JsonSerializerOptions.Strict);
        Require(sources is { Length: <= 480 });
        var lines = MethodSource.Lines(Profile.Method);
        foreach (var source in sources)
        {
            Require(source != null && Completed(source.ImportId) && source.Position > 0);
            Require(entries.TryGetValue((source.ImportId, source.Position - 1), out var entry)
                && entry.ExternalMessageId == source.SourceId && messages[(entry.ExternalChatId, source.SourceId)].Role == source.Role
                && Text(source.Kind, 128) && Text(source.Quote, 2000) && lines.Remove(source.Quote));
        }
    }

    private void ValidateCards()
    {
        var words = Index(Words, w => w.Id);
        var mistakes = Index(Mistakes, m => m.Id);
        var cards = Index(Cards, c => c.Id);
        foreach (var entry in Words.Cast<CourseEntry>().Concat(Mistakes).Concat(Cards))
            Require(entry.CourseId == Course.Id && entry.Id != Guid.Empty && Field(entry.Context, CourseEntry.ContextLimit));
        foreach (var word in Words)
            Require(Text(word.Term, VocabularyItem.TermLimit) && Text(word.Meaning, VocabularyItem.MeaningLimit));
        foreach (var mistake in Mistakes)
            Require(Text(mistake.Original, LearnerError.ExampleLimit) && Text(mistake.Correction, LearnerError.ExampleLimit)
                && mistake.Original != mistake.Correction && Field(mistake.Explanation, LearnerError.ExplanationLimit)
                && mistake.Occurrences is >= 1 and <= LearnerError.OccurrenceLimit);
        foreach (var card in Cards)
            Require(Text(card.Front, Flashcard.FrontLimit) && Text(card.Back, Flashcard.BackLimit));
        Index(CardRevisions, r => (r.CardId, r.Version));
        foreach (var revision in CardRevisions)
            Require(revision.CourseId == Course.Id && cards.TryGetValue(revision.CardId, out var card)
                && revision.Version < card.Version && Text(revision.Front, Flashcard.FrontLimit)
                && Text(revision.Back, Flashcard.BackLimit) && Field(revision.Context, CourseEntry.ContextLimit));

        var batches = Index(Batches, b => b.Id);
        Index(BatchItems, i => i.VocabularyId);
        Index(BatchItems, i => i.CardId);
        var counts = BatchItems.CountBy(i => i.BatchId).ToDictionary();
        foreach (var batch in Batches)
        {
            var count = counts.GetValueOrDefault(batch.Id);
            Require(batch.CourseId == Course.Id && batch.Id != Guid.Empty && count is >= 1 and <= 50);
            Require(batch.UndoneAt is { } time
                ? Utc(time) && batch.ArchivedCount >= 0 && batch.ArchivedCount <= count
                : batch.ArchivedCount == 0);
        }
        foreach (var item in BatchItems)
            Require(item.CourseId == Course.Id && batches.ContainsKey(item.BatchId) && cards.ContainsKey(item.CardId)
                && words.TryGetValue(item.VocabularyId, out var word)
                && item.VocabularyVersion >= 1 && item.VocabularyVersion <= word.Version);

        // A mistake can have a schedule before its first text edit creates a saved flashcard.
        ValidateReviews(id => Math.Max(cards.GetValueOrDefault(id)?.Version ?? 0, mistakes.GetValueOrDefault(id)?.Version ?? 0));
    }

    private sealed record Snapshot(Guid CardId, int State, int? Step, double Stability, double Difficulty,
        DateTimeOffset Due, DateTimeOffset LastReview);

    private void ValidateReviews(Func<Guid, long> cardVersion)
    {
        var states = Index(ReviewStates, s => s.CardId);
        Index(ReviewLogs, l => l.EventId);
        var latest = new Dictionary<Guid, ReviewLog>();
        foreach (var log in ReviewLogs)
        {
            Require(log.CourseId == Course.Id && log.EventId != Guid.Empty && states.ContainsKey(log.CardId)
                && log.CardVersion >= 1 && log.CardVersion <= cardVersion(log.CardId) && log.Rating is >= 1 and <= 4
                && Utc(log.ReviewedAt) && Utc(log.DueAt) && log.DueAt > log.ReviewedAt && Text(log.Algorithm, 128));
            Require(log.ReviewVersion == (latest.GetValueOrDefault(log.CardId)?.ReviewVersion ?? 0) + 1);
            latest[log.CardId] = log;
        }
        foreach (var state in ReviewStates)
        {
            Require(latest.TryGetValue(state.CardId, out var log) && state.CourseId == Course.Id
                && state.Version == log.ReviewVersion && Utc(state.DueAt) && state.DueAt == log.DueAt
                && state.Algorithm == log.Algorithm);
            var snapshot = JsonSerializer.Deserialize<Snapshot>(state.StateJson, JsonSerializerOptions.Strict);
            // FSRS assigns its own card id. Check the persisted schedule without rerunning the algorithm.
            Require(snapshot != null && snapshot.CardId != Guid.Empty && snapshot.Difficulty is >= 1 and <= 10
                && double.IsFinite(snapshot.Stability) && snapshot.Stability > 0
                && Utc(snapshot.Due) && snapshot.Due == state.DueAt
                && Utc(snapshot.LastReview) && snapshot.LastReview == log.ReviewedAt
                && (snapshot.State, snapshot.Step) is (1, 0 or 1) or (2, null) or (3, 0));
        }
    }

    private static Dictionary<TKey, T> Index<T, TKey>(T[] rows, Func<T, TKey> key) where TKey : notnull
    {
        var result = new Dictionary<TKey, T>(rows.Length);
        foreach (var row in rows) Require(result.TryAdd(key(row), row));
        return result;
    }

    private static bool Utc(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;
    private static bool Field(string value, int max) => value.Length <= max && !value.Contains('\0');
    private static bool Text(string value, int max) => !string.IsNullOrWhiteSpace(value) && Field(value, max);

    private static void Require([DoesNotReturnIf(false)] bool valid)
    {
        if (!valid) throw new JsonException();
    }
}
