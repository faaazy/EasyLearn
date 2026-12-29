using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Conversations;

internal interface IAiGateway
{
    Task<TrialResult> ContinueLesson(Guid id, LessonContext context, string answer, long position, CancellationToken ct);
}

internal sealed class DemoGateway : IAiGateway
{
    public Task<TrialResult> ContinueLesson(Guid id, LessonContext context, string answer, long position,
        CancellationToken ct) => Task.FromResult(new TrialResult(TrialStatus.Completed,
            DemoTeacher.NextTask(context.Kind, context.ExplanationLanguage, position)));
}

// Only test hosts supply a simulated route and transport. No browser-controlled permissions.
internal sealed class TrialGateway(DbContextOptions<LearningDb> options, CurrentOwner owner,
    TrialBudget budget, ProviderRoute primary, ProviderRoute? fallback,
    Func<ProviderRoute, TrialRequest, CancellationToken, Task<TrialResponse>> invoke,
    bool allowSimulation = false) : IAiGateway
{
    public Task<TrialResult> ContinueLesson(Guid id, LessonContext context, string answer, long position,
        CancellationToken ct) =>
        new ProviderTrial(context, budget, UsageJournal.ForTrial(options, owner, id), invoke)
            .Run(primary, fallback, answer, ct, allowSimulation, context.BudgetUsd);
}
