using System.ComponentModel.DataAnnotations;

namespace EasyLearn.Api.Data;

internal abstract class CourseEntry : OwnedRow
{
    internal const int ContextLimit = 1000;

    public Guid CourseId { get; init; }
    public Guid Id { get; init; }
    [MaxLength(ContextLimit)] public required string Context { get; set; }
    public bool Archived { get; set; }
}
