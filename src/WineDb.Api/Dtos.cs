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

    public static WineListItem ToListItem(Wine w) => new(
        w.Id,
        w.RawLabel,
        w.Producer,
        w.Grape,
        w.Grapes.OrderBy(g => g.Ordinal).Select(g => g.Grape).ToList(),
        w.Region,
        w.Country,
        w.Vintage,
        w.Colour.ToString(),
        w.PriceAud,
        w.PriceConfidence.ToString(),
        w.TastingNotes != null,
        w.VideoId,
        w.Video?.Title ?? "",
        w.Video?.PublishedAt,
        w.StartSeconds,
        WatchUrl(w.VideoId, w.StartSeconds));
}
