using System.ComponentModel.DataAnnotations;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Imports;

internal static partial class ImportEndpoints
{
    internal sealed record TaskPreview(Guid CourseId, string? CurrentTask, string Version, Entry? Source);
    internal sealed record TaskRequest(string Version, [property: MaxLength(4000)] string Text,
        string SourceId, bool Confirmed);

    private sealed record TaskContext(Guid ImportId, Guid CourseId, ConversationState Lesson, ImportedMessage? Source)
    {
        // A re-import can revise the same source ID without changing the lesson.
        public string Version(long lessonVersion) => $"{ImportId:N}.{lessonVersion}.{Source?.Version ?? 0}";
    }

    private static async Task<TaskContext?> LoadTask(Guid id, LearningDb db, bool forUpdate, CancellationToken ct)
    {
        var course = await db.ChatImports.Where(i => i.Id == id && i.NextOffset == i.Total)
            .Select(i => (Guid?)i.CourseId).SingleOrDefaultAsync(ct);
        if (course is null) return null;

        if (forUpdate) await LockCourse(db, course.Value, ct);
        var lesson = await db.Conversations.Where(c => c.CourseId == course && c.Kind == "lesson")
            .Select(c => c.State).SingleAsync(ct);
        var source = await Rows(db).Where(r => r.ImportId == id && r.Message.Role == "assistant")
            .OrderByDescending(r => r.Position).Select(r => r.Message).FirstOrDefaultAsync(ct);
        return new TaskContext(id, course.Value, lesson, source);
    }

    private static async Task<IResult> PreviewTask(Guid id, LearningDb db, CancellationToken ct)
    {
        var task = await LoadTask(id, db, false, ct);
        if (task is null) return TypedResults.NotFound();
        var source = task.Source;
        return TypedResults.Ok(new TaskPreview(task.CourseId, task.Lesson.LastTask, task.Version(task.Lesson.Version),
            source is null ? null : new Entry(source.ExternalMessageId, source.Role, source.Text)));
    }

    private static async Task<IResult> ApplyTask(Guid id, TaskRequest request, LearningDb db, CancellationToken ct)
    {
        if (!request.Confirmed || !Valid(request.Text, 4000) || !Valid(request.SourceId) || !Valid(request.Version))
            return ApiError.ForStatus(400);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var task = await LoadTask(id, db, true, ct);
        if (task is null) return TypedResults.NotFound();
        var lesson = task.Lesson;
        if (task.Source?.ExternalMessageId != request.SourceId) return TaskConflict();
        if (request.Version != task.Version(lesson.Version))
        {
            // A lost response can be retried only while the exact result is still current.
            if (request.Version == task.Version(lesson.Version - 1) && lesson.TaskImportId == id
                && lesson.LastTask == request.Text)
                return TypedResults.NoContent();
            return TaskConflict();
        }

        lesson.LastTask = request.Text;
        lesson.TaskImportId = id;
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A new conversation turn advanced the lesson after the preview check.
            return TaskConflict();
        }
        return TypedResults.NoContent();
    }

    private static IResult TaskConflict() => ApiError.Create(409,
        "Задание или источник изменились. Проверьте их ещё раз.",
        "The task or its source changed. Review them again.");
}
