namespace EasyLearn.Api.Data;

public abstract class OwnedRow
{
    public Guid OwnerId { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Course : OwnedRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ClientRequestId { get; init; }
    public required string Title { get; init; }
    public string StudyLanguage { get; init; } = "en";
    public required string ExplanationLanguage { get; init; }
    public LearningProfile Profile { get; init; } = null!;
    public List<Conversation> Conversations { get; init; } = [];

    public static Course Create(Guid ownerId, string title, string explanationLanguage, Guid? clientRequestId = null) => new()
    {
        OwnerId = ownerId,
        ClientRequestId = clientRequestId,
        Title = title,
        ExplanationLanguage = explanationLanguage,
        Profile = new() { OwnerId = ownerId },
        Conversations = Conversation.Kinds.Select(kind => new Conversation
        {
            OwnerId = ownerId,
            Kind = kind,
            State = new() { OwnerId = ownerId }
        }).ToList()
    };
}

public sealed class LearningProfile : OwnedRow
{
    public Guid CourseId { get; set; }
    public string Method { get; set; } = "";
    [System.Text.Json.Serialization.JsonInclude]
    internal string MethodSourcesJson { get; set; } = "[]";
    public string Note { get; set; } = "";
}

public sealed class Conversation : OwnedRow
{
    public static readonly string[] Kinds = ["lesson", "grammar", "speaking"];
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public required string Kind { get; init; }
    public ConversationState State { get; init; } = null!;
    public List<Message> Messages { get; } = [];

    public void Append(string text, Guid? clientMessageId = null)
    {
        if (clientMessageId is null)
        {
            State.LastTask = text;
            State.TaskImportId = null;
        }

        Messages.Add(new Message
        {
            OwnerId = OwnerId,
            Position = ++State.LastPosition,
            Role = clientMessageId is null ? "demo" : "user",
            ClientMessageId = clientMessageId,
            Text = text
        });
    }
}

public sealed class ConversationState : OwnedRow
{
    public Guid ConversationId { get; set; }
    public string? LastTask { get; set; }
    public Guid? TaskImportId { get; set; }
    public long LastPosition { get; set; }
    public Guid? AttemptId { get; set; }
    public DateTimeOffset? AttemptExpiresAt { get; set; }
}

public sealed class Message : OwnedRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public long Position { get; init; }
    public required string Role { get; init; }
    public required string Text { get; init; }
    public Guid? ClientMessageId { get; init; }
}

public sealed class ChatImport : OwnedRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CourseId { get; init; }
    public required string ExternalChatId { get; init; }
    public required string BranchId { get; init; }
    public int Total { get; set; }
    public int NextOffset { get; set; }
    public bool Incomplete { get; set; }
}

public sealed class ImportedMessage : OwnedRow
{
    public Guid CourseId { get; init; }
    public required string ExternalChatId { get; init; }
    public required string ExternalMessageId { get; init; }
    public required string Role { get; set; }
    public required string Text { get; set; }
    public required string SourceText { get; set; }
}

public sealed class ImportEntry : OwnedRow
{
    public Guid ImportId { get; init; }
    public int Position { get; init; }
    public Guid CourseId { get; init; }
    public required string ExternalChatId { get; init; }
    public required string ExternalMessageId { get; init; }
}
