using System.Text.Json;
using WineDb.Core.Entities;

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
    decimal? PriceAud,
    string PriceConfidence,
    bool HasNotes,
    string VideoId,
    string VideoTitle,
    DateTime? PublishedAt,
    int? StartSeconds,
    string? WatchUrl);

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
    decimal? PriceAud,
    string PriceConfidence,
    string? TastingNotes,
    IReadOnlyList<string> Descriptors,
    string? Verdict,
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

/// <summary>Carries its country so the sidebar can narrow 231 regions to the ones in the country
/// already selected.</summary>
public record RegionFacet(string Value, int Count, string? Country);

public record Facets(
    IReadOnlyList<FacetValue> Colours,
    IReadOnlyList<FacetValue> Grapes,
    IReadOnlyList<FacetValue> Countries,
    IReadOnlyList<RegionFacet> Regions,
    decimal? MinPrice,
    decimal? MaxPrice,
    int TotalWines);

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
    decimal? PriceAud,
    PriceConfidence PriceConfidence,
    bool HasNotes,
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
            w.PriceAud,
            w.PriceConfidence,
            w.TastingNotes != null,
            w.VideoId,
            w.Video!.Title,
            w.Video.PublishedAt,
            w.StartSeconds));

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
        r.PriceAud,
        r.PriceConfidence.ToString(),
        r.HasNotes,
        r.VideoId,
        r.VideoTitle,
        r.PublishedAt,
        r.StartSeconds,
        WatchUrl(r.VideoId, r.StartSeconds));
}
