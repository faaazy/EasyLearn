using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

internal sealed class VocabularyItem : OwnedRow
{
    internal const int TermLimit = 160;
    internal const int MeaningLimit = 500;
    internal const int ContextLimit = 1000;

    public Guid CourseId { get; init; }
    public Guid Id { get; init; }
    [MaxLength(TermLimit)] public required string Term { get; set; }
    [MaxLength(MeaningLimit)] public required string Meaning { get; set; }
    [MaxLength(ContextLimit)] public required string Context { get; set; }
    public bool Archived { get; set; }
}
