using EasyLearn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Imports;

internal static partial class ImportEndpoints
{
    internal sealed record EvidenceItem(string SourceId, int Position, string Role, string Kind, string Quote);
    internal sealed record Evidence(int Scanned, int Total, List<EvidenceItem> Items);

    private static readonly (string Kind, string[] Prefixes)[] Markers =
    [
        ("structure", ["Структура урока:", "Давай разыграем ", "Lesson structure:", "Let's role-play ", "Let’s role-play "]),
        ("correction", ["Исправляй ", "Формат исправлений:", "Correct me ", "Correction format:"]),
        ("topic", ["Тема:", "Topic:"]),
        ("vocabulary", ["Слова:", "Словарь:", "Vocabulary:", "Words:"]),
        ("mistake", ["Ошибка:", "Mistake:"]),
        ("next", ["Дальше:", "Следующий шаг:", "Next step:", "Next:"])
    ];

    private static async Task<IResult> FindEvidence(Guid id, LearningDb db, CancellationToken ct)
    {
        var total = await db.ChatImports.Where(i => i.Id == id && i.NextOffset == i.Total)
            .Select(i => (int?)i.Total).SingleOrDefaultAsync(ct);
        if (total is null) return TypedResults.NotFound();

        return TypedResults.Ok(await ExtractEvidence(id, total.Value, db, ct));
    }

    private static async Task<IResult> ReadSource(Guid id, int position, LearningDb db, CancellationToken ct)
    {
        if (position < 1) return TypedResults.NotFound();
        var entry = await Rows(db).Where(r => r.ImportId == id && r.Position == position - 1
                && db.ChatImports.Any(i => i.Id == id && i.NextOffset == i.Total))
            .Select(r => new Entry(r.Message.ExternalMessageId, r.Message.Role, r.Message.Text))
            .SingleOrDefaultAsync(ct);
        return entry is null ? TypedResults.NotFound() : TypedResults.Ok(entry);
    }

    private static async Task<Evidence> ExtractEvidence(Guid id, int total, LearningDb db, CancellationToken ct)
    {
        var rows = await Rows(db).Where(r => r.ImportId == id)
            .OrderByDescending(r => r.Position).Take(80)
            .Select(r => new { r.Position, r.Message.ExternalMessageId, r.Message.Role, r.Message.Text })
            .ToArrayAsync(ct);
        var items = new List<EvidenceItem>();
        foreach (var row in rows.Reverse())
        {
            using var reader = new StringReader(row.Text);
            var seen = new HashSet<string>();
            while (reader.ReadLine() is { } line)
            {
                var quote = line.Trim();
                if (quote.Length is 0 or > 2000) continue;
                foreach (var (kind, prefixes) in Markers)
                {
                    if (seen.Contains(kind) || !prefixes.Any(p => quote.Length > p.Length &&
                            quote.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
                    items.Add(new(row.ExternalMessageId, row.Position + 1, row.Role, kind, quote));
                    seen.Add(kind);
                    break;
                }
            }
        }
        return new Evidence(rows.Length, total, items);
    }
}
