using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

// Each immutable row keeps the replaced card's Version. CreatedAt is the time of replacement.
internal sealed class CardRevision : OwnedRow
{
    public Guid CourseId { get; init; }
    public Guid CardId { get; init; }
    [MaxLength(Flashcard.FrontLimit)] public required string Front { get; init; }
    [MaxLength(Flashcard.BackLimit)] public required string Back { get; init; }
    [MaxLength(CourseEntry.ContextLimit)] public required string Context { get; init; }
}
