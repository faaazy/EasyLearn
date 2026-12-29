using System.Text.Json;

namespace EasyLearn.Api.Data;

// Keep the selected wording even when a later export revises the original message.
internal sealed record MethodSource(Guid ImportId, int Position, string SourceId, string Kind, string Role, string Quote)
{
    internal static MethodSource[] Read(LearningProfile profile) =>
        JsonSerializer.Deserialize<MethodSource[]>(profile.MethodSourcesJson)!;

    internal static HashSet<string> Lines(string method) =>
        method.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

    internal static void RetainMatching(LearningProfile profile)
    {
        var lines = Lines(profile.Method);
        profile.MethodSourcesJson = JsonSerializer.Serialize(Read(profile).Where(s => lines.Contains(s.Quote)));
    }
}
