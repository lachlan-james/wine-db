using WineDb.Core.Entities;

namespace WineDb.Api;

/// <summary>Counts for the filter sidebar, computed <em>under the current filter</em> so each list
/// only offers values that lead somewhere: pick Australia and Nebbiolo and the 231 regions become
/// the two that actually have one.
///
/// Every dimension is counted with its own filter dropped. Counting grapes with the grape filter
/// still applied would collapse that list to the single selected value and leave no way to change
/// it. The consequence is that the sidebar is asymmetric — the grape counts are "within Australia"
/// while the country counts are "within Nebbiolo" — so the columns don't sum against each other.
/// That's how drill-down facets always behave.
///
/// Same trick as <see cref="WineQuery"/>: pure IQueryable composition, so these are the expressions
/// EF translates against SQL Server and they also run against a list in tests.</summary>
public static class FacetQuery
{
    public static IQueryable<ColourCount> Colours(IQueryable<Wine> wines, WineFilter f) =>
        WineQuery.Apply(wines, f with { Colour = null })
            .GroupBy(w => w.Colour)
            .Select(g => new ColourCount(g.Key, g.Count()));

    /// <summary>Counts the canonical components, so a GSM counts towards Grenache, Shiraz and
    /// Mourvèdre alike. Narrowed by wine id rather than through the navigation property so the
    /// wine-side filter is reused verbatim.</summary>
    public static IQueryable<FacetValue> Grapes(
        IQueryable<Wine> wines, IQueryable<WineGrape> grapes, WineFilter f)
    {
        var ids = WineQuery.Apply(wines, f with { Grape = null }).Select(w => w.Id);

        return grapes.Where(g => ids.Contains(g.WineId))
            .GroupBy(g => g.Grape)
            .Select(g => new FacetValue(g.Key, g.Count()));
    }

    /// <summary>Drops the region filter as well as the country one: a region pins its country, which
    /// would leave the country list holding one entry and no way back out of it.</summary>
    public static IQueryable<FacetValue> Countries(IQueryable<Wine> wines, WineFilter f) =>
        WineQuery.Apply(wines, f with { Country = null, Region = null })
            .Where(w => w.Country != null)
            .GroupBy(w => w.Country!)
            .Select(g => new FacetValue(g.Key, g.Count()));

    /// <summary>Grouped by country too, so a region name shared across two countries stays two
    /// entries rather than one wrong count.</summary>
    public static IQueryable<RegionFacet> Regions(IQueryable<Wine> wines, WineFilter f) =>
        WineQuery.Apply(wines, f with { Region = null })
            .Where(w => w.Region != null)
            .GroupBy(w => new { Region = w.Region!, w.Country })
            .Select(g => new RegionFacet(g.Key.Region, g.Count(), g.Key.Country));

    /// <summary>Counts per score, with the enthusiasm filter itself dropped — same rule as every
    /// other dimension, so raising the threshold never empties the control that sets it. Unscored
    /// wines are left out entirely rather than counted as a bucket: there is no score to show.</summary>
    public static IQueryable<ScoreCount> Enthusiasm(IQueryable<Wine> wines, WineFilter f) =>
        WineQuery.Apply(wines, f with { MinEnthusiasm = null })
            .Where(w => w.Enthusiasm != null)
            .GroupBy(w => w.Enthusiasm!.Value)
            .Select(g => new ScoreCount(g.Key, g.Count()));

    /// <summary>Orders a facet list and keeps the selected value in it.
    ///
    /// Ordering is done here, in memory, because EF cannot translate an ORDER BY over the projected
    /// aggregate — it compiles and then 500s at runtime. A few hundred rows at most.
    ///
    /// The selected value is pinned on at zero when the other filters leave it unreachable (colour
    /// Orange with country France, say). Dropping it would take the option out of a
    /// <c>&lt;select&gt;</c> that still has it selected, and the control then looks like it silently
    /// reset itself. Showing it at zero next to an empty result reads as what it is.</summary>
    public static List<FacetValue> Finish(List<FacetValue> values, string? selected) =>
        Rank(Pin(values, selected, s => new FacetValue(s, 0)));

    public static List<RegionFacet> Finish(List<RegionFacet> values, WineFilter f) =>
        Rank(Pin(values, f.Region, s => new RegionFacet(s, 0, f.Country)));

    private static List<T> Pin<T>(List<T> values, string? selected, Func<string, T> make)
        where T : FacetValue =>
        selected is null || values.Any(v => string.Equals(v.Value, selected, StringComparison.OrdinalIgnoreCase))
            ? values
            : [.. values, make(selected)];

    private static List<T> Rank<T>(List<T> values) where T : FacetValue =>
        values.OrderByDescending(v => v.Count)
            .ThenBy(v => v.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>Intermediate for the enthusiasm facet: the group key is an int, and formatting it has
/// to happen after the query.</summary>
public record ScoreCount(int Score, int Count);

/// <summary>Intermediate for the colour facet only: the group key is the enum, and turning it into
/// its string name has to happen after the query, not inside it.</summary>
public record ColourCount(WineColour Colour, int Count);
