using System.Text.RegularExpressions;
using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Courses;

internal static class UsageExamples
{
    internal static async Task<IResult> List(Guid courseId, Guid id, LearningDb db, CancellationToken ct)
    {
        var entry = await db.VocabularyItems.AsNoTracking()
            .SingleOrDefaultAsync(v => v.CourseId == courseId && v.Id == id, ct);
        if (entry is null) return TypedResults.NotFound();

        var term = entry.Term.ToLowerInvariant();
        var conversations = db.Conversations.Where(c => c.CourseId == courseId).Select(c => c.Id);
        var messages = db.Messages.Where(m => conversations.Contains(m.ConversationId))
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Text);
        var completed = db.ChatImports.Where(i => i.CourseId == courseId && i.NextOffset == i.Total);
        var imports = db.ImportedMessages.Where(m => m.CourseId == courseId &&
            db.ImportEntries.Any(row => row.CourseId == courseId && row.ExternalChatId == m.ExternalChatId &&
                row.ExternalMessageId == m.ExternalMessageId && completed.Any(i => i.Id == row.ImportId)))
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Text);
        var examples = new List<string>();
        var phrase = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(term) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        foreach (var source in new[] { messages, imports })
        {
            // Bound the amount of history read, including for very common words.
            await foreach (var text in source.Where(s => s.ToLower().Contains(term)).Take(30)
                               .AsAsyncEnumerable().WithCancellation(ct))
            {
                foreach (var part in Regex.Split(text, @"(?<=[.!?])\s+|[\r\n]+"))
                {
                    var sentence = part.Trim();
                    if (sentence.Length is 0 or > 400 || sentence == entry.Context ||
                        sentence.Equals(term, StringComparison.OrdinalIgnoreCase) ||
                        examples.Contains(sentence) || !phrase.IsMatch(sentence)) continue;
                    examples.Add(sentence);
                    if (examples.Count == 5) return TypedResults.Ok(examples);
                }
            }
        }
        return TypedResults.Ok(examples);
    }
}
