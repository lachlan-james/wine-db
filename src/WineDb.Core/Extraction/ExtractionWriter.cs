using Microsoft.EntityFrameworkCore;
using WineDb.Core.Entities;
using WineDb.Core.Parsing;

namespace WineDb.Core.Extraction;

/// <summary>Applies a pass 1 result to the database.
///
/// Wines are matched by (VideoId, OrdinalInVideo) and updated in place rather than deleted and
/// reinserted, so a re-extraction of an unchanged lineup keeps the tasting notes pass 2 already
/// wrote. Ordinals that no longer exist are removed.</summary>
public static class ExtractionWriter
{
    public static async Task ApplyAsync(
        WineDbContext db,
        Video video,
        WineExtractionResult result,
        string model,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        if (!result.HasWineLineup || result.Wines.Count == 0)
        {
            await db.Wines.Where(w => w.VideoId == video.Id).ExecuteDeleteAsync(ct);
            await MarkAsync(db, video.Id, ExtractionState.NoWines, model, now, ct);
            return;
        }

        // end_seconds is derived here, never asked of the model. The boundary is the next entry in
        // the index — which is why non-wine entries like "Group Chat!" have to be parsed too.
        var entries = TimestampIndex.Parse(DescriptionCleaner.Clean(video.Description));

        var existing = await db.Wines
            .Where(w => w.VideoId == video.Id)
            .ToDictionaryAsync(w => w.OrdinalInVideo, ct);

        var ordinal = 0;
        foreach (var extracted in result.Wines.OrderBy(w => w.Ordinal))
        {
            ordinal++;

            var start = extracted.StartSeconds;
            var end = start is { } s ? TimestampIndex.ResolveEndSeconds(entries, s, video.DurationSeconds) : (int?)null;

            var label = WineLabel.Resolve(extracted.RawLabel, start, entries);
            if (WineLabel.LooksLikeUrl(label) || label.Length == 0)
            {
                label = WineLabel.Compose(
                    extracted.Vintage, extracted.Producer, extracted.Grape, extracted.RawLabel);
            }

            if (!existing.TryGetValue(ordinal, out var wine))
            {
                wine = new Wine
                {
                    VideoId = video.Id,
                    OrdinalInVideo = ordinal,
                    RawLabel = label,
                    NormalizedKey = string.Empty
                };
                db.Wines.Add(wine);
            }

            wine.RawLabel = label;
            wine.Producer = extracted.Producer;
            wine.Vintage = extracted.Vintage;
            wine.Grape = extracted.Grape;
            wine.Region = extracted.Region;
            wine.Country = extracted.Country;
            wine.Colour = WineNormalizer.ParseColour(extracted.Colour);
            wine.PurchaseUrl = extracted.PurchaseUrl;
            wine.StartSeconds = start;
            wine.EndSeconds = end;
            wine.NormalizedKey = WineNormalizer.BuildKey(
                extracted.Producer, extracted.Vintage, extracted.Grape, label);

            // A price stated in the description is weaker evidence than one said aloud, which
            // pass 2 may upgrade to Stated.
            if (extracted.PriceAud is { } price)
            {
                wine.PriceAud = price;
                if (wine.PriceConfidence == PriceConfidence.Unknown)
                {
                    wine.PriceConfidence = PriceConfidence.Inferred;
                }
            }
        }

        var stale = existing.Keys.Where(k => k > ordinal).ToList();
        if (stale.Count > 0)
        {
            await db.Wines
                .Where(w => w.VideoId == video.Id && stale.Contains(w.OrdinalInVideo))
                .ExecuteDeleteAsync(ct);
        }

        await db.SaveChangesAsync(ct);
        await MarkAsync(db, video.Id, ExtractionState.Extracted, model, now, ct);
    }

    public static Task MarkFailedAsync(
        WineDbContext db, string videoId, string error, CancellationToken ct) =>
        db.Videos
            .Where(v => v.Id == videoId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.ExtractionState, ExtractionState.Failed)
                .SetProperty(v => v.ExtractionError, error.Length > 1000 ? error[..1000] : error), ct);

    private static Task MarkAsync(
        WineDbContext db, string videoId, ExtractionState state, string model, DateTime now, CancellationToken ct) =>
        db.Videos
            .Where(v => v.Id == videoId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.ExtractionState, state)
                .SetProperty(v => v.ExtractedAt, now)
                .SetProperty(v => v.ExtractionModel, model)
                .SetProperty(v => v.ExtractionError, (string?)null), ct);
}
