namespace WineDb.Core.Entities;

/// <summary>One product in the retailer's catalogue, as of the last <c>sync-retail</c> run.
///
/// This is a cache of someone else's data, not our own: it is replaced wholesale on every sync, and
/// nothing but <c>sync-retail</c> writes to it. It exists because resolving a wine's purchase link
/// needs the whole catalogue in hand — a delisted vintage is matched by falling back to the same wine
/// under a different year — and because keeping the snapshot means re-resolving costs no HTTP.
///
/// Different Drop only. The channel links there for 744 of 1,308 purchase URLs and everything else is
/// a long tail of ones and twos, so a second retailer is a migration for the day it happens rather
/// than a column today.</summary>
public class RetailListing
{
    /// <summary>Shopify product handle, the last path segment of the product URL. Stable, unique per
    /// shop, and exactly what <see cref="Wine.PurchaseUrl"/> already contains.</summary>
    public required string Handle { get; set; }

    public required string Title { get; set; }

    /// <summary>Shopify's <c>vendor</c> — the producer, already a clean field, no parsing needed.</summary>
    public string? Vendor { get; set; }

    public decimal? PriceAud { get; set; }

    /// <summary>True when any variant is purchasable. A listing can be live but sold out, which is a
    /// different thing from delisted and worth showing differently.</summary>
    public bool InStock { get; set; }

    /// <summary>Parsed off the front of the handle. Null for NV wines.</summary>
    public int? Vintage { get; set; }

    /// <summary><c>Wines</c>, <c>Mixed Packs</c>, <c>Spirits</c>… Only wines are matched.</summary>
    public string? ProductType { get; set; }

    public DateTime FetchedAt { get; set; }
}
