namespace EasyLearn.Api.Data;

internal sealed class ReviewLog : OwnedRow
{
    public Guid EventId { get; init; }
    public Guid CourseId { get; init; }
    public Guid CardId { get; init; }
    public int Rating { get; init; }
    public long CardVersion { get; init; }
    public long ReviewVersion { get; init; }
    public DateTimeOffset ReviewedAt { get; init; }
    public DateTimeOffset DueAt { get; init; }
    public required string Algorithm { get; init; }
}
