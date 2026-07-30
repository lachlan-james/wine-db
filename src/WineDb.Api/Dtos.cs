using System.Text.Json;
using WineDb.Core.Entities;
using WineDb.Core.Retail;

namespace WineDb.Api;

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>Row shape for the list table. Deliberately flat — one row is one mention in one video.</summary>
public record WineListItem(
    int Id,
    string RawLabel,
    string? Producer,
    string? Grape,
    IReadOnlyList<string> Grapes,
    string? Region,
    string? Country,
    int? Vintage,
    string Colour,
    bool HasNotes,
    string? PurchaseUrl,
    RetailPrice? Retail,
    Enthusiasm? Enthusiasm,
    string VideoId,
    string VideoTitle,
    DateTime? PublishedAt,
    int? StartSeconds,
    string? WatchUrl);

/// <summary>What the wine costs at the shop right now, as of the last <c>sync-retail</c>.
///
/// <paramref name="Vintage"/> and <paramref name="IsDifferentVintage"/> are both here on purpose: when
/// the tasted year has sold through the price is for another bottle, and the UI has to say so rather
/// than quietly show a number. <paramref name="CheckedAt"/> is shown for the same reason — a stored
/// price with no date is a lie waiting to happen.</summary>
public record RetailPrice(
    decimal? PriceAud,
    bool InStock,
    int? Vintage,
    bool IsDifferentVintage,
    DateTime CheckedAt);

/// <summary>How well received the wine was, scored from its verdict. Null when it was never scored
/// — 136 wines carry no verdict at all, and "we never asked" is not "unremarkable".
///
/// The flags ride alongside the score because the number alone hides the distinction the UI most
/// needs to make: a Divisive 3 and a plain 3 are different recommendations.</summary>
public record Enthusiasm(int Score, IReadOnlyList<string> Flags);

public record WineDetail(
    int Id,
    string RawLabel,
    string? Producer,
    string? Grape,
    IReadOnlyList<string> Grapes,
    string? Region,
    string? Country,
    int? Vintage,
    string Colour,
    // Both prices live here: PriceAud is what was said on the video (62 wines), Retail is what it
    // costs at the shop today (580). The list shows only the latter; the panel has room to caveat both.
    decimal? PriceAud,
    string PriceConfidence,
    RetailPrice? Retail,
    string? TastingNotes,
    IReadOnlyList<string> Descriptors,
    string? Verdict,
    Enthusiasm? Enthusiasm,
    string? PurchaseUrl,
    int OrdinalInVideo,
    int? StartSeconds,
    int? EndSeconds,
    string VideoId,
    string VideoTitle,
    DateTime? PublishedAt,
    string VideoUrl,
    string? WatchUrl,
    IReadOnlyList<WineMention> AlsoTastedIn);

/// <summary>Another row sharing this wine's <c>NormalizedKey</c> — the same bottle in another video.</summary>
public record WineMention(int Id, string VideoId, string VideoTitle, DateTime? PublishedAt, int? StartSeconds);

public record FacetValue(string Value, int Count);

/// <summary>Carries its country so a region name that exists in two countries stays distinguishable
/// in the sidebar.</summary>
public record RegionFacet(string Value, int Count, string? Country) : FacetValue(Value, Count);

/// <summary>Counts under the current filter — see <see cref="FacetQuery"/>. The price bounds are the
/// exception: they describe the whole collection, not the filtered slice.</summary>
public record Facets(
    IReadOnlyList<FacetValue> Colours,
    IReadOnlyList<FacetValue> Grapes,
    IReadOnlyList<FacetValue> Countries,
    IReadOnlyList<RegionFacet> Regions,
    /// <summary>One entry per score present, "5" down to "0". Buckets, not a range: 1,253 of 1,389
    /// wines are scored, and the count next to each is what tells you whether "4 and up" is worth
    /// clicking.</summary>
    IReadOnlyList<FacetValue> Enthusiasm,
    decimal? MinPrice,
    decimal? MaxPrice,
    int TotalWines,
    int ScoredWines);

public record VideoDetail(
    string Id,
    string Title,
    string? Description,
    DateTime? PublishedAt,
    int? DurationSeconds,
    string Url,
    IReadOnlyList<WineListItem> Wines);

/// <summary>The columns a list row actually needs, pulled straight out of SQL.
///
/// Exists because <c>Include(w =&gt; w.Video)</c> selects every Video column, and one of them is
/// <c>TranscriptVtt</c> — the whole auto-caption file. SQL Server then carries that LOB through the
/// <c>ORDER BY ... OFFSET/FETCH</c> over all 1,389 joined rows, which measured 25.1 seconds for a
/// single page. Projecting the two fields the row displays takes it to milliseconds.</summary>
public record WineRow(
    int Id,
    string RawLabel,
    string? Producer,
    string? Grape,
    List<string> Grapes,
    string? Region,
    string? Country,
    int? Vintage,
    WineColour Colour,
    bool HasNotes,
    string? PurchaseUrl,
    decimal? RetailPriceAud,
    bool? RetailInStock,
    int? RetailVintage,
    RetailMatch RetailMatch,
    DateTime? RetailCheckedAt,
    int? Enthusiasm,
    EnthusiasmFlags EnthusiasmFlags,
    string VideoId,
    string VideoTitle,
    DateTime? PublishedAt,
    int? StartSeconds);

public static class Dto
{
    /// <summary>The payoff of storing timestamps: one click to the moment the wine is poured.</summary>
    public static string? WatchUrl(string videoId, int? startSeconds) =>
        startSeconds is null ? null : $"https://www.youtube.com/watch?v={videoId}&t={startSeconds}s";

    public static string VideoUrl(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    public static IReadOnlyList<string> ParseDescriptors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            // Written by an LLM pass; a malformed row should not take the detail page down.
            return [];
        }
    }

    /// <summary>Projection every list row must go through. Selects only the columns the row shows —
    /// see <see cref="WineRow"/> for why that matters.</summary>
    public static IQueryable<WineRow> ToRows(IQueryable<Wine> wines) =>
        wines.Select(w => new WineRow(
            w.Id,
            w.RawLabel,
            w.Producer,
            w.Grape,
            w.Grapes.OrderBy(g => g.Ordinal).Select(g => g.Grape).ToList(),
            w.Region,
            w.Country,
            w.Vintage,
            w.Colour,
            w.TastingNotes != null,
            // Narrow columns, and they ride on the fetch-by-id query rather than the sorted one, so
            // they cost the page nothing — see the note on WineRow.
            w.PurchaseUrl,
            w.RetailPriceAud,
            w.RetailInStock,
            w.RetailVintage,
            w.RetailMatch,
            w.RetailCheckedAt,
            w.Enthusiasm,
            w.EnthusiasmFlags,
            w.VideoId,
            w.Video!.Title,
            w.Video.PublishedAt,
            w.StartSeconds));

    /// <summary>Null unless sync-retail actually resolved this wine to a listing — a wine with no
    /// price at the shop shows an em dash, not a zero.</summary>
    public static RetailPrice? ToRetailPrice(
        decimal? price, bool? inStock, int? vintage, RetailMatch match, DateTime? checkedAt) =>
        checkedAt is { } at && match is RetailMatch.Exact or RetailMatch.DifferentVintage
            ? new RetailPrice(price, inStock ?? false, vintage, match == RetailMatch.DifferentVintage, at)
            : null;

    /// <summary>Null unless the wine was actually scored. The flags are named individually rather
    /// than sent as the [Flags] integer — the UI shows them as chips, and a bitmask on the wire is a
    /// second thing to keep in step for no benefit.</summary>
    public static Enthusiasm? ToEnthusiasm(int? score, EnthusiasmFlags flags) =>
        score is { } s
            ? new Enthusiasm(s, Enum.GetValues<EnthusiasmFlags>()
                .Where(v => v != EnthusiasmFlags.None && flags.HasFlag(v))
                .Select(v => v.ToString())
                .ToList())
            : null;

    public static WineListItem ToListItem(WineRow r) => new(
        r.Id,
        r.RawLabel,
        r.Producer,
        r.Grape,
        r.Grapes,
        r.Region,
        r.Country,
        r.Vintage,
        r.Colour.ToString(),
        r.HasNotes,
        r.PurchaseUrl,
        ToRetailPrice(r.RetailPriceAud, r.RetailInStock, r.RetailVintage, r.RetailMatch, r.RetailCheckedAt),
        ToEnthusiasm(r.Enthusiasm, r.EnthusiasmFlags),
        r.VideoId,
        r.VideoTitle,
        r.PublishedAt,
        r.StartSeconds,
        WatchUrl(r.VideoId, r.StartSeconds));
}
