using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Extraction;
using WineDb.Core.Parsing;

namespace WineDb.Ingest.Commands;

/// <summary>Recomputes wine labels from the timestamp index. No API calls, no spend.
///
/// Exists because the first backfill put product URLs in RawLabel for 17% of wines — the prompt
/// said "verbatim from the description" and the BUY THE WINES line qualifies just as well as the
/// timestamp entry does. The structured fields were correct throughout, so this repairs the
/// display label from data already on disk rather than re-running extraction.</summary>
public static class RelabelWinesCommand
{
    public static async Task<int> RunAsync(WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        var videoIds = await db.Wines
            .Where(w => opts.VideoId == null || w.VideoId == opts.VideoId)
            .Select(w => w.VideoId)
            .Distinct()
            .ToListAsync(ct);

        var changed = 0;
        var scanned = 0;

        foreach (var videoId in videoIds)
        {
            ct.ThrowIfCancellationRequested();

            var video = await db.Videos.FirstAsync(v => v.Id == videoId, ct);
            var entries = TimestampIndex.Parse(DescriptionCleaner.Clean(video.Description));
            var wines = await db.Wines.Where(w => w.VideoId == videoId).ToListAsync(ct);

            foreach (var wine in wines)
            {
                scanned++;

                var label = WineLabel.Resolve(wine.RawLabel, wine.StartSeconds, entries);
                if (WineLabel.LooksLikeUrl(label) || label.Length == 0)
                {
                    label = WineLabel.Compose(wine.Vintage, wine.Producer, wine.Grape, wine.RawLabel);
                }

                if (string.Equals(label, wine.RawLabel, StringComparison.Ordinal))
                {
                    continue;
                }

                if (opts.DryRun)
                {
                    Log.Information("  {VideoId} #{Ordinal}: {Old}  ->  {New}",
                        videoId, wine.OrdinalInVideo, Truncate(wine.RawLabel), label);
                }
                else
                {
                    wine.RawLabel = label;
                    wine.NormalizedKey = WineNormalizer.BuildKey(
                        wine.Producer, wine.Vintage, wine.Grape, label);
                }

                changed++;
            }

            if (!opts.DryRun)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        Log.Information("relabel-wines: {Changed} of {Scanned} wines {Verb}",
            changed, scanned, opts.DryRun ? "would change" : "relabelled");
        return 0;
    }

    private static string Truncate(string s) => s.Length <= 60 ? s : s[..60] + "…";
}
