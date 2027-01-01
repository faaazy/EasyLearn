namespace EasyLearn.Api.Data;

internal sealed class OwnerActivity : OwnedRow
{
    // Opening a conversation must not invalidate an edit on another device.
    public long EditVersion { get; set; }
    public Guid? RecentConversationId { get; set; }
    public Conversation? RecentConversation { get; set; }
}

internal sealed class CourseCover : OwnedRow
{
    public Guid CourseId { get; init; }
    public required string Cover { get; set; }
}

internal sealed class ActivityMark : OwnedRow
{
    public Guid ConversationId { get; init; }
    public Conversation Conversation { get; init; } = null!;
    public DateOnly Day { get; init; }
}
