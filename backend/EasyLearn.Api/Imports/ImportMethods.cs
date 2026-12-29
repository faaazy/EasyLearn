using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Imports;

internal static partial class ImportEndpoints
{
    internal sealed record MethodPreview(Guid CourseId, string CourseTitle, string Method, string Trial, string Version);
    internal sealed record Selection(string SourceId, string Kind, string Quote);
    internal sealed record MethodRequest([property: MaxLength(2000)] string Method, string Version, bool Confirmed,
        Selection[]? Sources = null);

    private sealed record MethodContext(Guid ImportId, string Title, string Language, LearningProfile Profile,
        long Position, long LessonVersion)
    {
        public string Version(long profileVersion) => $"method.{ImportId:N}.{profileVersion}.{LessonVersion}";
    }

    private static async Task<MethodContext?> LoadMethod(Guid id, LearningDb db, bool forUpdate, CancellationToken ct)
    {
        var lesson = from i in db.ChatImports
                     join c in db.Conversations on i.CourseId equals c.CourseId
                     where i.Id == id && i.NextOffset == i.Total && c.Kind == "lesson"
                     select c;
        if (forUpdate)
        {
            var lessonId = await lesson.Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
            if (lessonId is null) return null;
            // Hold the previewed lesson still while checking and updating the profile.
            await db.LockConversationStateAsync(lessonId.Value, ct);
        }

        return await lesson.Select(c => new MethodContext(id, c.Course.Title, c.Course.ExplanationLanguage,
            c.Course.Profile, c.State.LastPosition, c.State.Version)).SingleOrDefaultAsync(ct);
    }

    private static async Task<IResult> PreviewMethod(Guid id, LearningDb db, CancellationToken ct)
    {
        var context = await LoadMethod(id, db, false, ct);
        if (context is null) return TypedResults.NotFound();
        var profile = context.Profile;
        var trial = DemoTeacher.NextTask("lesson", context.Language, context.Position);
        return TypedResults.Ok(new MethodPreview(profile.CourseId, context.Title, profile.Method, trial,
            context.Version(profile.Version)));
    }

    private static async Task<string?> VerifySources(Guid id, MethodRequest request, LearningDb db, CancellationToken ct)
    {
        if (request.Sources is not { Length: > 0 } selected) return "[]";
        if (selected.Length > 480 || selected.Any(s => s is null || !Valid(s.SourceId)
                || !Valid(s.Kind) || !Valid(s.Quote, 2000))) return null;

        var lines = MethodSource.Lines(request.Method);
        if (selected.Any(s => !lines.Contains(s.Quote)) ||
            selected.DistinctBy(s => s.Quote).Count() != selected.Length) return null;

        var import = await db.ChatImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (import is null || import.NextOffset != import.Total) return null;
        var evidence = await ExtractEvidence(id, import.Total, db, ct);
        var wanted = selected.ToHashSet();
        var verified = evidence.Items.Where(e => wanted.Contains(new Selection(e.SourceId, e.Kind, e.Quote)))
            .Select(e => new MethodSource(id, e.Position, e.SourceId, e.Kind, e.Role, e.Quote)).ToArray();
        return verified.Length == selected.Length ? JsonSerializer.Serialize(verified) : null;
    }

    private static async Task<IResult> ApplyMethod(Guid id, MethodRequest request, LearningDb db, CancellationToken ct)
    {
        if (!request.Confirmed || !Valid(request.Method, 2000) || !Valid(request.Version))
            return ApiError.ForStatus(400);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Match the course-before-lesson lock order of task restoration and exclude revised exports.
        if (request.Sources is { Length: > 0 })
        {
            var course = await db.ChatImports.Where(i => i.Id == id && i.NextOffset == i.Total)
                .Select(i => (Guid?)i.CourseId).SingleOrDefaultAsync(ct);
            if (course is null) return TypedResults.NotFound();
            await LockCourse(db, course.Value, ct);
        }
        var context = await LoadMethod(id, db, true, ct);
        if (context is null) return TypedResults.NotFound();
        var profile = context.Profile;
        var sources = await VerifySources(id, request, db, ct);
        if (sources is null) return ApiError.ForStatus(400);
        if (request.Version != context.Version(profile.Version))
        {
            if (request.Version == context.Version(profile.Version - 1) && request.Method == profile.Method
                && sources == profile.MethodSourcesJson)
                return TypedResults.NoContent();
            return MethodConflict();
        }

        profile.Method = request.Method;
        profile.MethodSourcesJson = sources;
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return MethodConflict();
        }
        return TypedResults.NoContent();
    }

    private static IResult MethodConflict() => ApiError.Create(409,
        "Профиль курса или урок изменился. Проверьте методику и пример ещё раз.",
        "The course profile or lesson changed. Review the method and example again.");
}
