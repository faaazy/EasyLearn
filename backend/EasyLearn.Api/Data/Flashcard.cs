using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

internal sealed class Flashcard : CourseEntry
{
    internal const int FrontLimit = 500;
    internal const int BackLimit = 1000;

    [MaxLength(FrontLimit)] public required string Front { get; set; }
    [MaxLength(BackLimit)] public required string Back { get; set; }
}
