using System.Data;
using System.Text.Json.Serialization;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class ActivityEndpoints
{
    internal sealed record Recent(Guid CourseId, string Kind);
    internal sealed record CoverItem(Guid CourseId, string Cover);
    internal sealed record MarkItem(Guid CourseId, DateOnly Day, string Kind);
    internal sealed record Activity(long Version, Recent? Recent, CoverItem[] Covers, MarkItem[] Marks);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Change(string Type, Guid CourseId, string? Kind = null, string? Cover = null,
        DateOnly? Day = null, bool? Done = null,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] long? Version = null)
    {
        internal bool IsValid() => CourseId != Guid.Empty && Type switch
        {
            "recent" => Conversation.Kinds.Contains(Kind) && Cover is null && Day is null
                && Done is null && Version is null,
            "cover" => Cover is "lake" or "london" && Kind is null && Day is null
                && Done is null && Version >= 0,
            "mark" => Conversation.Kinds.Contains(Kind) && Cover is null && Day.HasValue
                && Done.HasValue && Version >= 0,
            _ => false
        };
    }

    internal static void MapActivity(this RouteGroupBuilder api)
    {
        var activity = api.MapGroup("/activity").WithTags("Activity");
        activity.MapGet("", Read).Produces<Activity>();
        activity.MapPatch("", Update).Produces<Activity>().ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<Activity> Read(LearningDb db, CancellationToken ct)
    {
        // All three queries must reflect the same version even during a concurrent edit.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var result = await Snapshot(db, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<Activity> Snapshot(LearningDb db, CancellationToken ct)
    {
        var activity = await db.OwnerActivities.Select(a => new
        {
            a.EditVersion,
            Recent = a.RecentConversation == null ? null :
                new Recent(a.RecentConversation.CourseId, a.RecentConversation.Kind)
        }).SingleOrDefaultAsync(ct);
        if (activity is null) return new Activity(0, null, [], []);

        var covers = await db.CourseCovers.OrderBy(c => c.CourseId)
            .Select(c => new CoverItem(c.CourseId, c.Cover)).ToArrayAsync(ct);
        var marks = await db.ActivityMarks.OrderBy(m => m.Day).ThenBy(m => m.ConversationId)
            .Select(m => new MarkItem(m.Conversation.CourseId, m.Day, m.Conversation.Kind)).ToArrayAsync(ct);
        return new Activity(activity.EditVersion, activity.Recent, covers, marks);
    }

    private static async Task<IResult> Update(Change change, LearningDb db, CancellationToken ct)
    {
        if (!change.IsValid()) return ApiError.ForStatus(400);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // No row exists on the first write. Serialize edits across API instances from the start.
        var key = $"activity:{db.OwnerId}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);

        Guid? conversationId = null;
        if (change.Kind is not null)
        {
            conversationId = await db.Conversations
                .Where(c => c.CourseId == change.CourseId && c.Kind == change.Kind)
                .Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
            if (conversationId is null) return TypedResults.NotFound();
        }
        else if (!await db.Courses.AnyAsync(c => c.Id == change.CourseId, ct))
            return TypedResults.NotFound();

        var activity = await db.OwnerActivities.SingleOrDefaultAsync(ct);
        if (change.Version is long expected && expected != (activity?.EditVersion ?? 0))
            return ApiError.Create(409, "Данные занятий изменились. Обновите их и повторите правку.",
                "Activity has changed. Refresh and edit it again.");
        if (activity is null)
        {
            activity = new OwnerActivity { OwnerId = db.OwnerId };
            db.OwnerActivities.Add(activity);
        }

        switch (change.Type)
        {
            case "recent":
                activity.RecentConversationId = conversationId;
                break;
            case "cover":
                var cover = await db.CourseCovers.SingleOrDefaultAsync(c => c.CourseId == change.CourseId, ct);
                if (cover?.Cover == change.Cover) break;
                if (cover is null)
                    db.CourseCovers.Add(new CourseCover
                    {
                        OwnerId = db.OwnerId, CourseId = change.CourseId, Cover = change.Cover!
                    });
                else
                    cover.Cover = change.Cover!;
                activity.EditVersion++;
                break;
            case "mark":
                var mark = await db.ActivityMarks.SingleOrDefaultAsync(
                    m => m.ConversationId == conversationId && m.Day == change.Day, ct);
                if ((mark is not null) == change.Done) break;
                if (mark is null)
                    db.ActivityMarks.Add(new ActivityMark
                    {
                        OwnerId = db.OwnerId, ConversationId = conversationId!.Value, Day = change.Day!.Value
                    });
                else
                    db.ActivityMarks.Remove(mark);
                activity.EditVersion++;
                break;
        }

        await db.SaveChangesAsync(ct);
        var result = await Snapshot(db, ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok(result);
    }
}
