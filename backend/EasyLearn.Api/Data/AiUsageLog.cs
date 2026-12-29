using EasyLearn.Api.Conversations;

namespace EasyLearn.Api.Data;

internal sealed class AiUsageLog : OwnedRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConversationId { get; init; }
    public string Model { get; init; } = null!;
    public string Operation { get; init; } = null!;
    public long DurationMs { get; init; }
    public TrialStatus Status { get; init; }
    public int? InputTokens { get; init; }
    public int? OutputTokens { get; init; }
    public decimal? CostUsd { get; init; }

    private AiUsageLog() { }

    public AiUsageLog(Guid ownerId, Guid conversationId, TrialUsage usage)
    {
        OwnerId = ownerId;
        ConversationId = conversationId;
        Model = usage.Model;
        Operation = usage.Operation;
        DurationMs = usage.DurationMs;
        Status = usage.Status;
        InputTokens = usage.InputTokens;
        OutputTokens = usage.OutputTokens;
        CostUsd = usage.CostUsd;
    }
}
