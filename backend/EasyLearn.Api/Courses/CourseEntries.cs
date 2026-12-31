using System.Linq.Expressions;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal sealed class CourseEntries<TItem, TResponse>(
    string collection, Func<TItem, TResponse> describe, Func<IResult> conflict,
    Expression<Func<TItem, int>>? priority = null)
    where TItem : CourseEntry
{
    internal async Task<IResult> List(Guid courseId, LearningDb db, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
            return TypedResults.NotFound();

        var query = db.Set<TItem>().AsNoTracking().Where(e => e.CourseId == courseId);
        var ordered = priority is null
            ? query.OrderByDescending(e => e.CreatedAt)
            : query.OrderByDescending(priority).ThenByDescending(e => e.CreatedAt);
        var items = await ordered.ThenBy(e => e.Id).ToArrayAsync(ct);
        return TypedResults.Ok(items.Select(describe).ToArray());
    }

    internal async Task<IResult> Create(TItem entry, Func<TItem, bool> matches, LearningDb db, CancellationToken ct)
    {
        if (entry.Id == Guid.Empty) return ApiError.ForStatus(400);
        if (!await db.Courses.AnyAsync(c => c.Id == entry.CourseId, ct))
            return TypedResults.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Concurrent retries may arrive at different API instances before the first insert.
        var key = $"{collection}:{db.OwnerId}:{entry.CourseId}:{entry.Id}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        var item = await db.Set<TItem>().SingleOrDefaultAsync(
            e => e.CourseId == entry.CourseId && e.Id == entry.Id, ct);
        if (item is null)
        {
            entry.OwnerId = db.OwnerId;
            item = entry;
            db.Add(item);
            await db.SaveChangesAsync(ct);
        }
        else if (!matches(item))
            return conflict();

        await transaction.CommitAsync(ct);
        return TypedResults.Json(describe(item), statusCode: StatusCodes.Status201Created);
    }

    internal async Task<IResult> Update(Guid courseId, Guid id, long version, bool archived,
        Action<TItem> edit, LearningDb db, CancellationToken ct)
    {
        if (id == Guid.Empty || version < 1) return ApiError.ForStatus(400);
        var item = await db.Set<TItem>().SingleOrDefaultAsync(
            e => e.CourseId == courseId && e.Id == id, ct);
        if (item is null) return TypedResults.NotFound();
        if (item.Version != version) return conflict();

        edit(item);
        item.Archived = archived;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return conflict();
        }
        return TypedResults.Ok(describe(item));
    }
}
