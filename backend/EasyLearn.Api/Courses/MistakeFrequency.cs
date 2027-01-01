using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class MistakeFrequency
{
    internal const int AutomaticCardThreshold = 2;

    internal static async Task<Dictionary<LearnerError, int>> Count(
        LearningDb db, LearnerError[] mistakes, CancellationToken ct)
    {
        if (mistakes.Length == 0) return [];

        var phrases = mistakes.ToDictionary(e => e, e => Phrase(e.Original));
        var byCourse = mistakes.ToLookup(e => e.CourseId);
        var counts = mistakes.ToDictionary(e => e, _ => 0);
        var courseIds = byCourse.Select(group => group.Key).ToArray();

        // The EXISTS filter counts a shared imported message once, even across several branches.
        var messages = from m in db.Messages
                       join c in db.Conversations on m.ConversationId equals c.Id
                       where m.Role == "user" && courseIds.Contains(c.CourseId)
                       select new { c.CourseId, m.Text };
        var imports = db.ImportedMessages
            .Where(m => m.Role == "user" && courseIds.Contains(m.CourseId) &&
                db.ImportEntries.Any(row => row.CourseId == m.CourseId && row.ExternalChatId == m.ExternalChatId &&
                    row.ExternalMessageId == m.ExternalMessageId && db.ChatImports.Any(i =>
                        i.Id == row.ImportId && i.NextOffset == i.Total)))
            .Select(m => new { m.CourseId, m.Text });

        // One streaming query. LIKE ANY is only a prefilter, the literal boundary check decides.
        var filters = phrases.Values.Distinct().Select(p => "%" + p.Replace('\\', '_') + "%").ToArray();
        var candidates = messages.Concat(imports).Where(m => filters.Any(p => EF.Functions.Like(m.Text, p)));
        await foreach (var message in candidates.AsAsyncEnumerable().WithCancellation(ct))
        {
            foreach (var mistake in byCourse[message.CourseId])
                if (ContainsPhrase(message.Text, phrases[mistake]))
                    counts[mistake]++;
        }

        // A saved example is evidence of one occurrence, not an extra hit on top of the messages.
        foreach (var mistake in mistakes) counts[mistake] = Math.Max(1, counts[mistake]);
        return counts;
    }

    private static string Phrase(string original)
    {
        var trimmed = original.Trim(' ', '.', '!', '?', ',', ':', ';', '…', '"', '“', '”', '«', '»', '(', ')');
        return trimmed.Length == 0 ? original : trimmed;
    }

    private static bool ContainsPhrase(string text, string phrase)
    {
        for (var start = 0; start < text.Length;)
        {
            var match = text.IndexOf(phrase, start, StringComparison.Ordinal);
            if (match < 0) break;
            var end = match + phrase.Length;
            if ((match == 0 || !char.IsLetterOrDigit(text[match - 1])) &&
                (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
            start = match + 1;
        }
        return false;
    }
}
