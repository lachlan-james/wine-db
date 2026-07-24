using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Core.Parsing;

namespace WineDb.Ingest.Commands;

/// <summary>Rebuilds the canonical grape rows from each wine's verbatim grape string. No API calls,
/// no spend, fully idempotent — it recomputes from data already on disk, so it can be re-run
/// whenever <see cref="GrapeParser"/> learns a new variety.</summary>
public static class NormalizeGrapesCommand
{
    public static async Task<int> RunAsync(WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        var wines = await db.Wines
            .Where(w => opts.VideoId == null || w.VideoId == opts.VideoId)
            .Include(w => w.Grapes)
            .OrderBy(w => w.Id)
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        var changed = 0;
        var unresolved = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var wine in wines)
        {
            ct.ThrowIfCancellationRequested();

            var parsed = GrapeParser.Parse(wine.Grape);

            // A segment the parser could not resolve comes back verbatim. That is the safe outcome,
            // but it is also the signal for what the dictionary is still missing, so report it.
            if (wine.Grape is { } raw && parsed.Count == 1 && parsed[0] == raw.Trim() && LooksUnparsed(raw))
            {
                unresolved[raw] = unresolved.GetValueOrDefault(raw) + 1;
            }

            var current = wine.Grapes.OrderBy(g => g.Ordinal).Select(g => g.Grape).ToList();
            if (current.SequenceEqual(parsed, StringComparer.Ordinal))
            {
                continue;
            }

            changed++;

            if (opts.DryRun)
            {
                Log.Information("  #{Id} {Raw}  ->  {Parsed}",
                    wine.Id, wine.Grape ?? "(none)", parsed.Count == 0 ? "(none)" : string.Join(" + ", parsed));
                continue;
            }

            wine.Grapes.Clear();
            for (var i = 0; i < parsed.Count; i++)
            {
                wine.Grapes.Add(new WineGrape { WineId = wine.Id, Ordinal = i, Grape = parsed[i] });
            }
        }

        if (unresolved.Count > 0)
        {
            Log.Information("{Count} grape string(s) left unsplit — add them to GrapeParser if they are varieties: {Values}",
                unresolved.Count, unresolved.OrderByDescending(kv => kv.Value).Take(20).Select(kv => $"{kv.Key} x{kv.Value}"));
        }

        if (opts.DryRun)
        {
            Log.Information("normalize-grapes: {Changed} of {Total} wines would change. Dry run — nothing written.",
                changed, wines.Count);
            return 0;
        }

        await db.SaveChangesAsync(ct);

        var distinct = await db.WineGrapes.Select(g => g.Grape).Distinct().CountAsync(ct);
        Log.Information("normalize-grapes: {Changed} of {Total} wines updated, {Distinct} distinct varieties.",
            changed, wines.Count, distinct);
        return 0;
    }

    /// <summary>A multi-word or separator-carrying string that came back as one value is one the
    /// dictionary did not recognise. A plain single variety coming back unchanged is just correct.</summary>
    private static bool LooksUnparsed(string raw) =>
        raw.Contains('/') || raw.Contains(',') || raw.Contains(" - ") || raw.Contains(" and ");
}
