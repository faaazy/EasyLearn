using System.ComponentModel.DataAnnotations;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class CourseEndpoints
{
    internal sealed record CourseSummary(Guid Id, string Title, string StudyLanguage, string ExplanationLanguage);
    internal sealed record CreateCourse(
        [property: MaxLength(120)] string Title, string StudyLanguage, string ExplanationLanguage,
        Guid? ClientRequestId = null);
    internal sealed record Profile(string Method, string Note, MethodSource[] Sources);
    internal sealed record EditProfile(
        [property: MaxLength(2000)] string? Method = null,
        [property: MaxLength(4000)] string? Note = null,
        [property: MaxLength(2000)] string? ExpectedMethod = null);
    internal sealed record ConversationSummary(Guid Id, string Kind, string? LastTask, Guid? TaskImportId);
    internal sealed record OpenConversation(string Kind);

    internal static void MapCourses(this RouteGroupBuilder api)
    {
        var courses = api.MapGroup("/courses").WithTags("Courses");
        courses.MapGet("", async (LearningDb db, CancellationToken ct) =>
            await db.Courses.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id)
                .Select(c => new CourseSummary(c.Id, c.Title, c.StudyLanguage, c.ExplanationLanguage))
                .ToListAsync(ct));
        courses.MapPost("", Create).Produces<CourseSummary>(201).ProducesProblem(400).ProducesProblem(409);
        courses.MapGet("/{id:guid}/profile", ReadProfile).Produces<Profile>().ProducesProblem(404);
        courses.MapPatch("/{id:guid}/profile", UpdateProfile)
            .Produces<Profile>().ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        courses.MapGet("/{id:guid}/conversations", ListConversations)
            .Produces<ConversationSummary[]>().ProducesProblem(404);
        courses.MapPost("/{id:guid}/conversations", Open)
            .Produces<ConversationSummary>().ProducesProblem(400).ProducesProblem(404);
    }

    private static async Task<IResult> Create(CreateCourse request, LearningDb db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 120 || request.Title.Contains('\0'))
            return ApiError.Create(400, "Введите название до 120 символов.", "Enter a title of up to 120 characters.");
        if (request.StudyLanguage != "en" || request.ExplanationLanguage is not ("ru" or "en"))
            return ApiError.Create(400, "Выберите английский курс и объяснения на русском или английском.",
                "Choose an English course with explanations in Russian or English.");

        if (request.ClientRequestId == Guid.Empty)
            return ApiError.ForStatus(400);

        var title = request.Title.Trim();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        Course? course = null;
        if (request.ClientRequestId is Guid requestId)
        {
            // The course row doesn't exist yet. Serialize retries before looking up the unique key.
            var key = $"course:{db.OwnerId}:{requestId}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
            course = await db.Courses.SingleOrDefaultAsync(c => c.ClientRequestId == requestId, ct);
            if (course is not null && (course.Title != title || course.StudyLanguage != request.StudyLanguage
                || course.ExplanationLanguage != request.ExplanationLanguage))
                return ApiError.Create(409, "С этим идентификатором уже создан другой курс.",
                    "This request ID has already been used for a different course.");
        }
        if (course is null)
        {
            course = Course.Create(db.OwnerId, title, request.ExplanationLanguage, request.ClientRequestId);
            db.Courses.Add(course);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return TypedResults.Json(
            new CourseSummary(course.Id, course.Title, course.StudyLanguage, course.ExplanationLanguage),
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ReadProfile(Guid id, LearningDb db, CancellationToken ct)
    {
        var profile = await db.LearningProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.CourseId == id, ct);
        return profile is null ? TypedResults.NotFound() : TypedResults.Ok(new Profile(profile.Method, profile.Note, MethodSource.Read(profile)));
    }

    private static async Task<IResult> UpdateProfile(Guid id, EditProfile request,
        LearningDb db, CancellationToken ct)
    {
        if ((request.Method is null && request.Note is null) ||
            request.Method is { Length: > 2000 } || request.Note is { Length: > 4000 } ||
            request.ExpectedMethod is { Length: > 2000 } || request.ExpectedMethod?.Contains('\0') == true ||
            request.Method?.Contains('\0') == true || request.Note?.Contains('\0') == true)
            return ApiError.Create(400,
                "Укажите методику до 2000 символов или заметку до 4000 символов.",
                "Enter a method up to 2000 characters or a note up to 4000 characters.");

        var profile = await db.LearningProfiles.SingleOrDefaultAsync(p => p.CourseId == id, ct);
        if (profile is null)
            return TypedResults.NotFound();
        if (request.Method is not null && request.ExpectedMethod is not null && request.ExpectedMethod != profile.Method)
            return ProfileConflict();
        profile.Method = request.Method ?? profile.Method;
        if (request.Method is not null) MethodSource.RetainMatching(profile);
        profile.Note = request.Note ?? profile.Note;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ProfileConflict();
        }
        return TypedResults.Ok(new Profile(profile.Method, profile.Note, MethodSource.Read(profile)));
    }

    private static IResult ProfileConflict() => ApiError.Create(409,
        "Профиль изменился. Обновите страницу и повторите правку.",
        "The profile changed. Refresh the page and edit it again.");

    private static async Task<IResult> ListConversations(Guid id, LearningDb db, CancellationToken ct)
    {
        var items = await db.Conversations.Where(c => c.CourseId == id)
            .Select(c => new ConversationSummary(c.Id, c.Kind, c.State.LastTask, c.State.TaskImportId)).ToListAsync(ct);
        if (items.Count == 0)
            return TypedResults.NotFound();
        return TypedResults.Ok(items.OrderBy(item => Array.IndexOf(Conversation.Kinds, item.Kind)));
    }

    // All three branches are created atomically with the course. Opening one is idempotent.
    private static async Task<IResult> Open(Guid id, OpenConversation request,
        LearningDb db, CancellationToken ct)
    {
        if (!Conversation.Kinds.Contains(request.Kind))
            return ApiError.Create(400, "Выберите тип диалога.", "Select a conversation type.");

        var item = await db.Conversations.Where(c => c.CourseId == id && c.Kind == request.Kind)
            .Select(c => new ConversationSummary(c.Id, c.Kind, c.State.LastTask, c.State.TaskImportId))
            .SingleOrDefaultAsync(ct);
        return item is null ? TypedResults.NotFound() : TypedResults.Ok(item);
    }
}
