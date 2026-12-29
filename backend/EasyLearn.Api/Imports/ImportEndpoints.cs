using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Imports;

internal static partial class ImportEndpoints
{
    internal sealed record StartRequest(string ExternalChatId, string BranchId, int Total,
        bool Incomplete, bool ConfirmedIncomplete);
    internal sealed record Entry(string Id, string Role, string Text);
    internal sealed record Batch(int Offset, Entry[] Messages);
    internal sealed record Progress(Guid Id, int NextOffset);
    internal sealed record Saved(Guid Id, string Course, int Total, bool Incomplete, string Excerpt);
    internal sealed record History(Entry[] Messages, int? Before);

    internal static void MapImports(this RouteGroupBuilder api)
    {
        api.MapPost("/courses/{courseId:guid}/imports", Start).WithTags("Imports")
            .Produces<Progress>().ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        var imports = api.MapGroup("/imports").WithTags("Imports");
        imports.MapPost("/{id:guid}/batches", Append)
            .Produces<Progress>().ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        imports.MapGet("", List).Produces<Saved[]>().ProducesProblem(400);
        imports.MapGet("/{id:guid}", Read).Produces<History>().ProducesProblem(400).ProducesProblem(404);
        imports.MapGet("/{id:guid}/task", PreviewTask).Produces<TaskPreview>().ProducesProblem(404);
        imports.MapPost("/{id:guid}/task", ApplyTask)
            .Produces(204).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
        imports.MapGet("/{id:guid}/source/{position:int}", ReadSource).Produces<Entry>().ProducesProblem(404);
        imports.MapGet("/{id:guid}/evidence", FindEvidence).Produces<Evidence>().ProducesProblem(404);
        imports.MapGet("/{id:guid}/method", PreviewMethod).Produces<MethodPreview>().ProducesProblem(404);
        imports.MapPost("/{id:guid}/method", ApplyMethod)
            .Produces(204).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static bool Valid(string? value, int max = 128) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Contains('\0');

    private static IResult Conflict() => ApiError.Create(409,
        "Проверьте порядок и идентификаторы сообщений.", "Check message order and IDs.");

    // Branches of one chat share messages. Serialize writes at the course boundary.
    private static Task LockCourse(LearningDb db, Guid courseId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM learning."Courses"
            WHERE "OwnerId" = {db.OwnerId} AND "Id" = {courseId} FOR UPDATE
            """, ct);

    private static async Task<IResult> Start(Guid courseId, StartRequest request, LearningDb db, CancellationToken ct)
    {
        if (!Valid(request.ExternalChatId) || !Valid(request.BranchId) || request.Total is < 1 or > 50000
            || (request.Incomplete && !request.ConfirmedIncomplete))
            return ApiError.ForStatus(400);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCourse(db, courseId, ct);
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        var import = await db.ChatImports.SingleOrDefaultAsync(i => i.CourseId == courseId
            && i.ExternalChatId == request.ExternalChatId && i.BranchId == request.BranchId, ct);
        if (import is null)
        {
            import = new ChatImport
            {
                Id = Guid.NewGuid(), OwnerId = db.OwnerId, CourseId = courseId,
                ExternalChatId = request.ExternalChatId, BranchId = request.BranchId,
                Total = request.Total, Incomplete = request.Incomplete
            };
            db.ChatImports.Add(import);
            await db.SaveChangesAsync(ct);
        }
        else if (import.Total != request.Total || import.Incomplete != request.Incomplete)
            return Conflict();

        await transaction.CommitAsync(ct);
        return TypedResults.Ok(new Progress(import.Id, import.NextOffset));
    }

    private static async Task<IResult> Append(Guid id, Batch batch, LearningDb db, CancellationToken ct)
    {
        if (batch.Offset < 0 || batch.Messages is not { Length: >= 1 and <= 50 }
            || batch.Messages.Any(m => m is null || !Valid(m.Id) || !Valid(m.Text, 64000)
                || m.Role is not ("user" or "assistant")))
            return ApiError.ForStatus(400);

        var ids = batch.Messages.Select(m => m.Id).ToArray();
        if (ids.Distinct().Count() != ids.Length) return Conflict();

        var course = await db.ChatImports.Where(i => i.Id == id).Select(i => (Guid?)i.CourseId).SingleOrDefaultAsync(ct);
        if (course is null) return TypedResults.NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCourse(db, course.Value, ct);
        var import = await db.ChatImports.SingleOrDefaultAsync(i => i.Id == id, ct);
        if (import is null) return TypedResults.NotFound();
        if (batch.Offset > import.NextOffset || batch.Offset > import.Total - ids.Length)
            return Conflict();

        var positions = await db.ImportEntries.Where(e => e.ImportId == id && ids.Contains(e.ExternalMessageId))
            .ToDictionaryAsync(e => e.ExternalMessageId, e => e.Position, ct);
        var existing = await db.ImportedMessages.Where(m => m.CourseId == import.CourseId
            && m.ExternalChatId == import.ExternalChatId && ids.Contains(m.ExternalMessageId))
            .ToDictionaryAsync(m => m.ExternalMessageId, ct);

        for (var index = 0; index < ids.Length; index++)
        {
            var position = batch.Offset + index;
            var item = batch.Messages[index];
            if (positions.TryGetValue(item.Id, out var saved) ? saved != position : position < import.NextOffset)
                return Conflict();

            if (existing.TryGetValue(item.Id, out var message))
            {
                if (message.Role != item.Role) return Conflict();
                // A manual edit takes precedence over a revised export.
                if (message.Text == message.SourceText) message.Text = item.Text;
                message.SourceText = item.Text;
            }
            else
                db.ImportedMessages.Add(new ImportedMessage
                {
                    OwnerId = db.OwnerId, CourseId = import.CourseId, ExternalChatId = import.ExternalChatId,
                    ExternalMessageId = item.Id, Role = item.Role, Text = item.Text, SourceText = item.Text
                });

            if (position >= import.NextOffset)
                db.ImportEntries.Add(new ImportEntry
                {
                    OwnerId = db.OwnerId, CourseId = import.CourseId, ExternalChatId = import.ExternalChatId,
                    ImportId = id, Position = position, ExternalMessageId = item.Id
                });
        }

        var end = batch.Offset + ids.Length;
        import.NextOffset = Math.Max(import.NextOffset, end);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok(new Progress(id, end));
    }

    private static IQueryable<Row> Rows(LearningDb db) =>
        from e in db.ImportEntries
        join m in db.ImportedMessages
            on new { e.OwnerId, e.CourseId, e.ExternalChatId, e.ExternalMessageId }
            equals new { m.OwnerId, m.CourseId, m.ExternalChatId, m.ExternalMessageId }
        select new Row { ImportId = e.ImportId, Position = e.Position, Message = m };

    private sealed class Row
    {
        public Guid ImportId { get; init; }
        public int Position { get; init; }
        public required ImportedMessage Message { get; init; }
    }

    private static async Task<IResult> List(int? skip, LearningDb db, CancellationToken ct)
    {
        if (skip < 0) return ApiError.ForStatus(400);
        var query = from i in db.ChatImports
                    join course in db.Courses on i.CourseId equals course.Id
                    join row in Rows(db) on new { ImportId = i.Id, Position = i.Total - 1 }
                        equals new { row.ImportId, row.Position }
                    where i.NextOffset == i.Total
                    orderby i.UpdatedAt descending, i.Id
                    select new Saved(i.Id, course.Title, i.Total, i.Incomplete, row.Message.Text.Substring(0, 100));
        return TypedResults.Ok(await query.Skip(skip ?? 0).Take(20).ToArrayAsync(ct));
    }

    private static async Task<IResult> Read(Guid id, int? before, LearningDb db, CancellationToken ct)
    {
        if (before <= 0) return ApiError.ForStatus(400);
        if (!await db.ChatImports.AnyAsync(i => i.Id == id && i.NextOffset == i.Total, ct))
            return TypedResults.NotFound();
        var rows = await Rows(db).Where(r => r.ImportId == id && (before == null || r.Position < before))
            .OrderByDescending(r => r.Position).Take(40)
            .Select(r => new { r.Position, r.Message.ExternalMessageId, r.Message.Role, r.Message.Text })
            .ToArrayAsync(ct);
        var cursor = rows.LastOrDefault()?.Position;
        return TypedResults.Ok(new History(rows.Reverse().Select(r => new Entry(r.ExternalMessageId, r.Role, r.Text))
            .ToArray(), cursor > 0 ? cursor : null));
    }
}
