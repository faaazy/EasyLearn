using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

internal sealed class VocabularyItem : CourseEntry
{
    internal const int TermLimit = 160;
    internal const int MeaningLimit = 500;

    [MaxLength(TermLimit)] public required string Term { get; set; }
    [MaxLength(MeaningLimit)] public required string Meaning { get; set; }
}
