using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

internal sealed class LearnerError : CourseEntry
{
    internal const int ExampleLimit = 500;
    internal const int ExplanationLimit = 1000;
    internal const int OccurrenceLimit = 1_000_000;

    [MaxLength(ExampleLimit)] public required string Original { get; set; }
    [MaxLength(ExampleLimit)] public required string Correction { get; set; }
    [MaxLength(ExplanationLimit)] public required string Explanation { get; set; }
    public int Occurrences { get; set; } = 1;
}
