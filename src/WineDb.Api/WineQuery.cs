using WineDb.Core.Entities;
using WineDb.Core.Extraction;

namespace WineDb.Api;

public record WineFilter(
    string? Search = null,
    WineColour? Colour = null,
    string? Grape = null,
    string? Country = null,
    string? Region = null,
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    bool? HasNotes = null,
    bool? InStock = null,
    int? MinEnthusiasm = null);

/// <summary>Filtering and sorting for the wine list. Pure <see cref="IQueryable"/> composition so it
/// runs in SQL Server against the real DB and against a list in tests.</summary>
public static class WineQuery
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public static WineFilter ParseFilter(
        string? search, string? colour, string? grape, string? country, string? region,
        decimal? minPrice, decimal? maxPrice, bool? hasNotes, bool? inStock,
        int? minEnthusiasm = null) => new(
            Search: string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            Colour: Enum.TryParse<WineColour>(colour, ignoreCase: true, out var c) ? c : null,
            Grape: string.IsNullOrWhiteSpace(grape) ? null : grape.Trim(),
            Country: string.IsNullOrWhiteSpace(country) ? null : country.Trim(),
            Region: string.IsNullOrWhiteSpace(region) ? null : region.Trim(),
            MinPrice: minPrice,
            MaxPrice: maxPrice,
            HasNotes: hasNotes,
            InStock: inStock,
            MinEnthusiasm: minEnthusiasm is { } e
                ? Math.Clamp(e, VerdictScoringSchema.MinScore, VerdictScoringSchema.MaxScore)
                : null);

    public static IQueryable<Wine> Apply(IQueryable<Wine> q, WineFilter f)
    {
        if (f.Search is { } s)
        {
            // One box over label, provenance and the notes themselves — "lychee" should find the wine.
            q = q.Where(w =>
                w.RawLabel.Contains(s)
                || (w.Producer != null && w.Producer.Contains(s))
                || (w.Grape != null && w.Grape.Contains(s))
                || w.Grapes.Any(g => g.Grape.Contains(s))
                || (w.Region != null && w.Region.Contains(s))
                || (w.Country != null && w.Country.Contains(s))
                || (w.TastingNotes != null && w.TastingNotes.Contains(s))
                || (w.Descriptors != null && w.Descriptors.Contains(s)));
        }

        if (f.Colour is { } colour) q = q.Where(w => w.Colour == colour);

        // Matches the canonical components, not the verbatim string, so "Grenache" finds the GSM
        // and the "Cinsault Grenache" too.
        if (f.Grape is { } grape) q = q.Where(w => w.Grapes.Any(g => g.Grape == grape));
        if (f.Country is { } country) q = q.Where(w => w.Country == country);
        if (f.Region is { } region) q = q.Where(w => w.Region == region);

        // Filters the shop's price, which is what the list column shows. The video-mentioned price
        // lives on the detail panel and isn't filterable — it exists for only 62 wines and means
        // something different ("what was said out loud"), so mixing the two in one range would be a
        // range over two incompatible things.
        //
        // A price filter implies "has a price" — an unpriced wine is not a $0 wine.
        if (f.MinPrice is { } min) q = q.Where(w => w.RetailPriceAud != null && w.RetailPriceAud >= min);
        if (f.MaxPrice is { } max) q = q.Where(w => w.RetailPriceAud != null && w.RetailPriceAud <= max);

        if (f.HasNotes is true) q = q.Where(w => w.TastingNotes != null);
        if (f.HasNotes is false) q = q.Where(w => w.TastingNotes == null);

        // Buyable at the shop as of the last sync-retail. A wine we never resolved to a listing has a
        // null RetailInStock and is not "out of stock" — we simply don't know — so `false` matches only
        // the wines we do know are sold out.
        if (f.InStock is true) q = q.Where(w => w.RetailInStock == true);
        if (f.InStock is false) q = q.Where(w => w.RetailInStock == false);

        // Same shape as the price filter: an unscored wine is not a zero-enthusiasm wine. 136 wines
        // have no verdict to score, and asking for "3 and up" must not sweep them in or out on a
        // judgement nobody made.
        if (f.MinEnthusiasm is { } minScore) q = q.Where(w => w.Enthusiasm != null && w.Enthusiasm >= minScore);

        return q;
    }

    /// <summary>Whether the requested sort orders by enthusiasm.</summary>
    public static bool IsEnthusiasmSort(string? sort) =>
        sort?.ToLowerInvariant() is "enthusiasm" or "enthusiasm-asc";

    /// <summary>Restricts the set to scored wines when sorting by enthusiasm.
    ///
    /// Applied before the count and the sort, so "Most loved" shows a page of wines that were
    /// actually scored rather than 136 unscored ones piled at one end. Null is "we never asked",
    /// and there is no honest place to order it.</summary>
    public static IQueryable<Wine> ScopeToSort(IQueryable<Wine> q, string? sort) =>
        IsEnthusiasmSort(sort) ? q.Where(w => w.Enthusiasm != null) : q;

    /// <summary>Unknown sort keys fall back to <c>recent</c> rather than 400-ing — this is a browse UI.
    /// Every sort ends on Id so paging is stable when the primary key ties.</summary>
    public static IQueryable<Wine> Sort(IQueryable<Wine> q, string? sort) => sort?.ToLowerInvariant() switch
    {
        "oldest" => q.OrderBy(w => w.Video!.PublishedAt).ThenBy(w => w.Id),
        "label" => q.OrderBy(w => w.RawLabel).ThenBy(w => w.Id),
        "vintage" => q.OrderBy(w => w.Vintage == null).ThenByDescending(w => w.Vintage).ThenBy(w => w.Id),
        // Sorts the shop price for the same reason the filter does — it's the column being clicked.
        "price" => q.OrderBy(w => w.RetailPriceAud == null).ThenBy(w => w.RetailPriceAud).ThenBy(w => w.Id),
        "price-desc" => q.OrderBy(w => w.RetailPriceAud == null).ThenByDescending(w => w.RetailPriceAud).ThenBy(w => w.Id),
        // "Most loved". Unscored wines are already gone by here — see ScopeToSort. Within a score,
        // newest first, so the top of the list is buyable rather than a decade old.
        "enthusiasm" => q.OrderByDescending(w => w.Enthusiasm)
            .ThenByDescending(w => w.Video!.PublishedAt).ThenBy(w => w.Id),
        "enthusiasm-asc" => q.OrderBy(w => w.Enthusiasm)
            .ThenByDescending(w => w.Video!.PublishedAt).ThenBy(w => w.Id),
        _ => q.OrderByDescending(w => w.Video!.PublishedAt).ThenBy(w => w.Id),
    };

    public static (int Page, int PageSize) ClampPaging(int? page, int? pageSize) =>
        (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));

    /// <summary>A <c>NormalizedKey</c> is <c>producer|vintage|grape</c>. With both vintage and grape
    /// missing it degenerates to the producer alone and would group six unrelated wines together,
    /// so cross-video grouping is only offered when the key carries something beyond the producer.</summary>
    public static bool IsGroupableKey(int? vintage, string? grape) =>
        vintage != null || !string.IsNullOrEmpty(grape);
}
