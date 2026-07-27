using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Core.Retail;
using WineDb.Ingest.Retail;

namespace WineDb.Ingest.Commands;

/// <summary>Refreshes the retailer's catalogue and re-points each wine's purchase link at it. No LLM
/// spend, ~13 HTTP requests, idempotent — safe to re-run weekly to keep prices and stock current.
///
/// Two steps, both cheap: replace the <see cref="RetailListing"/> snapshot, then resolve every wine
/// with a purchase URL against it. A link whose exact vintage has sold through is re-pointed at the
/// same wine's current release and flagged <see cref="RetailMatch.DifferentVintage"/>, because that
/// price is real but is not a price for the bottle in the video.</summary>
public static class SyncRetailCommand
{
    public static async Task<int> RunAsync(
        WineDbContext db, ShopifyCatalogue catalogue, CliOptions opts, CancellationToken ct)
    {
        // --dry-run still fetches: it is a free GET against a public endpoint, and the whole point of
        // the rehearsal is to show what the real catalogue would do to our rows.
        var fetched = await catalogue.FetchAllAsync(opts.Limit, ct);
        if (fetched.Count == 0)
        {
            Log.Error("{Shop} returned an empty catalogue — refusing to wipe {Existing} stored listings.",
                catalogue.Shop, await db.RetailListings.CountAsync(ct));
            return 1;
        }

        var bottles = fetched.Count(RetailResolver.IsSingleBottle);
        Log.Information("{Total} products ({Bottles} single bottles, {Other} packs and other)",
            fetched.Count, bottles, fetched.Count - bottles);

        var byBase = RetailResolver.Index(fetched);

        // Only wines that actually link somewhere can resolve; the rest keep a null price.
        var wines = await db.Wines
            .Where(w => w.PurchaseUrl != null)
            .OrderBy(w => w.Id)
            .ToListAsync(ct);

        var counts = new Dictionary<RetailMatch, int>();
        var changed = 0;
        var priced = 0;
        var inStock = 0;
        var now = fetched[0].FetchedAt;
        var sample = new List<string>();

        foreach (var wine in wines)
        {
            ct.ThrowIfCancellationRequested();

            var (match, listing) = RetailResolver.Resolve(wine.PurchaseUrl, byBase, catalogue.Host);
            counts[match] = counts.GetValueOrDefault(match) + 1;
            if (listing?.PriceAud != null) priced++;
            if (listing?.InStock == true) inStock++;

            if (wine.RetailPriceAud != listing?.PriceAud || wine.RetailMatch != match) changed++;

            if (opts.DryRun)
            {
                if (sample.Count < 15)
                {
                    sample.Add($"#{wine.Id} {Trim(wine.RawLabel, 44)} -> {match} "
                               + $"{(listing?.PriceAud is { } p ? $"${p:0}" : "-")} "
                               + $"{(listing is null ? "" : listing.InStock ? "in stock" : "sold out")} "
                               + $"{listing?.Handle ?? ""}");
                }

                continue;
            }

            wine.RetailHandle = listing?.Handle;
            wine.RetailPriceAud = listing?.PriceAud;
            wine.RetailInStock = listing is null ? null : listing.InStock;
            wine.RetailVintage = listing?.Vintage;
            wine.RetailMatch = match;
            wine.RetailCheckedAt = now;
        }

        Log.Information(
            "Resolved {Total} linked wines: {Exact} exact, {Moved} priced off another vintage, "
            + "{Delisted} delisted here, {None} not a link to this shop.",
            wines.Count,
            counts.GetValueOrDefault(RetailMatch.Exact),
            counts.GetValueOrDefault(RetailMatch.DifferentVintage),
            counts.GetValueOrDefault(RetailMatch.Delisted),
            counts.GetValueOrDefault(RetailMatch.None));
        Log.Information("{Priced} carry a price, {InStock} in stock.", priced, inStock);

        if (opts.DryRun)
        {
            foreach (var line in sample) Log.Information("  {Line}", line);
            Log.Information("sync-retail: {Changed} wines would change. Dry run — nothing written.", changed);
            return 0;
        }

        // Replace the snapshot wholesale: it is a cache of their catalogue, and a delisted product
        // must disappear from it rather than linger at a stale price.
        await db.RetailListings.ExecuteDeleteAsync(ct);
        db.RetailListings.AddRange(fetched);
        await db.SaveChangesAsync(ct);

        Log.Information("sync-retail: {Listings} listings stored, {Changed} wines updated, checked at {At:u}.",
            fetched.Count, changed, now);
        return 0;
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}
