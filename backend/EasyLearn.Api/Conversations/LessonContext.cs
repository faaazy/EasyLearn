using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Conversations;

internal sealed record LessonTurn(string Role, string Text);

internal sealed record LessonContext(string Kind, string StudyLanguage, string ExplanationLanguage,
    string Method, long MethodVersion, string? LastTask, IReadOnlyList<LessonTurn> History)
{
    // E3.1 has no provider credentials, external routes or client-controlled permissions.
    public bool ExternalAllowed => false;
    public decimal BudgetUsd => 0m;

    public static async Task<LessonContext?> Read(Guid id, LearningDb db, CancellationToken ct)
    {
        var snapshot = await db.Conversations.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new
            {
                c.Kind, c.Course.StudyLanguage, c.Course.ExplanationLanguage,
                c.Course.Profile.Method, c.Course.Profile.Version, c.State.LastTask,
                Turns = c.Messages.OrderByDescending(m => m.Position).Take(8)
                    .Select(m => new LessonTurn(m.Role, m.Text)).ToList()
            }).SingleOrDefaultAsync(ct);
        if (snapshot is null) return null;

        // Keep a contiguous suffix of whole turns. Never truncate the method or active task.
        var remaining = 8000;
        var history = new List<LessonTurn>();
        foreach (var turn in snapshot.Turns)
        {
            if (turn.Text.Length > remaining) break;
            remaining -= turn.Text.Length;
            history.Add(turn);
        }
        history.Reverse();
        return new LessonContext(snapshot.Kind, snapshot.StudyLanguage, snapshot.ExplanationLanguage,
            snapshot.Method, snapshot.Version, snapshot.LastTask, history);
    }
}
