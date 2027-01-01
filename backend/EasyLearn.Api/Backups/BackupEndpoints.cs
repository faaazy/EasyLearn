using System.Data;
using System.Text.Json;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EasyLearn.Api.Backups;

internal static class BackupEndpoints
{
    internal sealed record Summary(string Title, int Conversations, int Messages, int ImportedMessages,
        int Words, int Mistakes, int Cards, int Reviews, int Batches, int Marks);

    internal static void MapBackups(this RouteGroupBuilder api)
    {
        var courses = api.MapGroup("/courses").WithTags("Backups");
        courses.MapGet("/{courseId:guid}/backup", Download)
            .Produces(200, contentType: "application/json").ProducesProblem(404).ProducesProblem(413);
        courses.MapPost("/backup/check", Check).Accepts<JsonElement>("application/json")
            .Produces<Summary>().ProducesProblem(400).ProducesProblem(413).ProducesProblem(415);
    }

    private static async Task<IResult> Download(Guid courseId, LearningDb db, CancellationToken ct)
    {
        // The entire export must refer to the same committed snapshot, even during a review.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        try
        {
            var file = await BackupFile.Write(db, courseId, ct);
            if (file is null) return TypedResults.NotFound();
            await tx.CommitAsync(ct);
            return TypedResults.Bytes(file.Bytes, "application/json", $"easylearn-{courseId}.json");
        }
        catch (BackupFile.TooLarge) { return TooLarge(); }
    }

    private static async Task<IResult> Check(HttpRequest request, DbContextOptions<LearningDb> options, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) return ApiError.ForStatus(415);
        if (request.ContentLength > BackupFile.Limit) return TooLarge();
        using var buffer = new MemoryStream((int)(request.ContentLength ?? 0));
        var chunk = new byte[64 * 1024];
        int count;
        while ((count = await request.Body.ReadAsync(chunk, ct)) != 0)
        {
            if (buffer.Length + count > BackupFile.Limit) return TooLarge();
            buffer.Write(chunk, 0, count);
        }

        try
        {
            var (data, hash) = BackupFile.Read(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
            // Never use an owner from the file or the live request. No commit path exists.
            await using var trial = new LearningDb(options, new CurrentOwner(Guid.NewGuid()));
            await using var tx = await trial.Database.BeginTransactionAsync(ct);
            await trial.RestoreAsync(data.Rows(), ct);
            var restored = await BackupFile.Write(trial, data.Course.Id, ct);
            await tx.RollbackAsync(ct);
            if (restored?.Sha256 != hash) return Invalid();

            return TypedResults.Ok(new Summary(data.Course.Title, data.Conversations.Length, data.Messages.Length,
                data.ImportedMessages.Length, data.Words.Length, data.Mistakes.Length, data.Cards.Length,
                data.ReviewLogs.Length, data.Batches.Length, data.Marks.Length));
        }
        catch (JsonException) { return Invalid(); }
        catch (BackupFile.TooLarge) { return TooLarge(); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException pg &&
            (pg.SqlState.StartsWith("23", StringComparison.Ordinal) || pg.SqlState.StartsWith("22", StringComparison.Ordinal)))
        {
            return Invalid();
        }
    }

    private static IResult Invalid() => ApiError.Create(400,
        "Копия повреждена или её формат не поддерживается.", "The backup is damaged or its format is unsupported.");

    private static IResult TooLarge() => ApiError.Create(413,
        "Размер копии превышает 20 МБ.", "The backup exceeds 20 MB.");
}
