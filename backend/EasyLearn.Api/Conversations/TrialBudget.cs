using System.Text.Json;

namespace EasyLearn.Api.Conversations;

internal sealed record TrialBudget(int ContextTokens, int MaxOutputTokens, Func<string, string, int?> CountTokens)
{
    public string? Fit(string model, LessonContext context, string answer)
    {
        if (MaxOutputTokens <= 0 || ContextTokens <= MaxOutputTokens || string.IsNullOrWhiteSpace(model))
            return null;

        var inputLimit = ContextTokens - MaxOutputTokens;
        for (var skip = 0; skip <= context.History.Count; skip++)
        {
            var json = JsonSerializer.Serialize(new
            {
                context.Kind, context.StudyLanguage, context.ExplanationLanguage,
                context.Method, context.MethodVersion, context.LastTask,
                History = context.History.Skip(skip),
                Answer = answer
            });
            var tokens = CountTokens(model, json);
            if (tokens is null or <= 0) return null;
            if (tokens <= inputLimit) return json;
        }
        return null;
    }
}
