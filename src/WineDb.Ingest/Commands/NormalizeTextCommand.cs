using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Parsing;

namespace WineDb.Ingest.Commands;

/// <summary>Decodes literal <c>\uXXXX</c> escape sequences left in the tasting-note columns. Free,
/// deterministic and idempotent — it recomputes from data already on disk.
///
/// Run it before <c>score-verdicts</c>, so the scoring pass isn't reading corrupted verdicts.</summary>
public static class NormalizeTextCommand
{
    public static async Task<int> RunAsync(WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        // Filtered in SQL first: on 1,389 wines this is a handful of rows, and pulling the whole
        // table (TastingNotes included) to test three fields in memory is a needless wide scan.
        var candidates = await db.Wines
            .Where(w => opts.VideoId == null || w.VideoId == opts.VideoId)
            .Where(w => (w.Verdict != null && EF.Functions.Like(w.Verdict, "%\\u%"))
                        || (w.TastingNotes != null && EF.Functions.Like(w.TastingNotes, "%\\u%"))
                        || (w.Descriptors != null && EF.Functions.Like(w.Descriptors, "%\\u%")))
            .OrderBy(w => w.Id)
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        var changed = 0;

        foreach (var wine in candidates)
        {
            ct.ThrowIfCancellationRequested();

            var verdict = TextUnescaper.Unescape(wine.Verdict);
            var notes = TextUnescaper.Unescape(wine.TastingNotes);
            var descriptors = TextUnescaper.UnescapeJsonArray(wine.Descriptors);

            if (verdict == wine.Verdict && notes == wine.TastingNotes && descriptors == wine.Descriptors)
            {
                continue;
            }

            changed++;

            if (opts.DryRun)
            {
                Report(wine.Id, "verdict", wine.Verdict, verdict);
                Report(wine.Id, "notes", wine.TastingNotes, notes);
                Report(wine.Id, "descriptors", wine.Descriptors, descriptors);
                continue;
            }

            wine.Verdict = verdict;
            wine.TastingNotes = notes;
            wine.Descriptors = descriptors;
        }

        if (opts.DryRun)
        {
            Log.Information("normalize-text: {Changed} of {Candidates} row(s) would change. "
                            + "Dry run — nothing written.", changed, candidates.Count);
            return 0;
        }

        await db.SaveChangesAsync(ct);
        Log.Information("normalize-text: {Changed} row(s) repaired.", changed);
        return 0;
    }

    private static void Report(int wineId, string field, string? before, string? after)
    {
        if (before == after)
        {
            return;
        }

        Log.Information("  #{Id} {Field}\n    before: {Before}\n    after:  {After}",
            wineId, field, Truncate(before), Truncate(after));
    }

    private static string Truncate(string? text) =>
        text is null ? "(null)" : text.Length <= 160 ? text : text[..160] + "…";
}
