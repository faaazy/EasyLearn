namespace EasyLearn.Api.Data;

internal sealed class CardBatch : OwnedRow
{
    public Guid CourseId { get; init; }
    public Guid Id { get; init; }
    public List<CardBatchItem> Items { get; } = [];
    public DateTimeOffset? UndoneAt { get; set; }
    public int ArchivedCount { get; set; }
}

// Keep the original selection even if the source or the card is later edited or archived.
internal sealed class CardBatchItem : OwnedRow
{
    public Guid CourseId { get; init; }
    public Guid BatchId { get; init; }
    public Guid VocabularyId { get; init; }
    public long VocabularyVersion { get; init; }
    public Guid CardId { get; init; }
    public Flashcard Card { get; init; } = null!;
}
