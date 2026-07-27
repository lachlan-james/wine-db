using WineDb.Core.Entities;

namespace WineDb.Core.Retail;

public enum RetailMatch
{
    /// <summary>No purchase link, or the link isn't to this retailer.</summary>
    None,

    /// <summary>The exact handle we captured is still listed — the price is for the wine as tasted.</summary>
    Exact,

    /// <summary>The captured vintage is gone but the same wine is listed under another year. The
    /// price is real, and it is a price for a different bottle to the one in the video.</summary>
    DifferentVintage,

    /// <summary>The link pointed here once and the wine is no longer in the catalogue at all.</summary>
    Delisted
}

public record RetailResolution(RetailMatch Match, RetailListing? Listing);

/// <summary>Points a wine's captured purchase link at a row in the current catalogue.
///
/// Pure and synchronous so it can be tested against a hand-built catalogue; <c>sync-retail</c> does
/// the fetching either side of it.</summary>
public static class RetailResolver
{
    /// <summary>Index a catalogue for resolution. Packs and spirits are excluded — a mixed case that
    /// happens to share a producer is not the wine, and matching one would put a $149 six-pack price
    /// against a single bottle.</summary>
    public static Dictionary<string, List<RetailListing>> Index(IEnumerable<RetailListing> catalogue)
    {
        var byBase = new Dictionary<string, List<RetailListing>>(StringComparer.OrdinalIgnoreCase);

        foreach (var listing in catalogue.Where(IsSingleBottle))
        {
            var key = RetailHandle.Base(listing.Handle);
            if (!byBase.TryGetValue(key, out var list))
            {
                byBase[key] = list = [];
            }

            list.Add(listing);
        }

        return byBase;
    }

    public static bool IsSingleBottle(RetailListing listing) =>
        string.Equals(listing.ProductType, "Wines", StringComparison.OrdinalIgnoreCase);

    public static RetailResolution Resolve(
        string? purchaseUrl, Dictionary<string, List<RetailListing>> byBase, string? shopHost = null)
    {
        var handle = RetailHandle.FromUrl(purchaseUrl, shopHost);
        if (handle is null) return new RetailResolution(RetailMatch.None, null);

        if (!byBase.TryGetValue(RetailHandle.Base(handle), out var candidates))
        {
            return new RetailResolution(RetailMatch.Delisted, null);
        }

        var exact = candidates.FirstOrDefault(
            c => string.Equals(c.Handle, handle, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return new RetailResolution(RetailMatch.Exact, exact);

        // Prefer something buyable, then the most recent vintage — that is the bottle a click would
        // actually put in the cart.
        var best = candidates
            .OrderByDescending(c => c.InStock)
            .ThenByDescending(c => c.Vintage ?? 0)
            .First();

        return new RetailResolution(RetailMatch.DifferentVintage, best);
    }
}
