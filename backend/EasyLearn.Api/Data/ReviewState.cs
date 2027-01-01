namespace EasyLearn.Api.Data;

// Version is the revision of the schedule, independent of the card text's version.
internal sealed class ReviewState : OwnedRow
{
    public Guid CourseId { get; init; }
    public Guid CardId { get; init; }
    public string StateJson { get; set; } = null!;
    public DateTimeOffset DueAt { get; set; }
    public string Algorithm { get; set; } = null!;
}
