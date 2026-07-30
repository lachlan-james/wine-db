using WineDb.Api;
using WineDb.Core.Entities;

namespace WineDb.Tests;

/// <summary>Facet counts are the same IQueryable composition as the filter, so they run against a
/// list here and are the exact expressions EF translates.</summary>
public class FacetQueryTests
{
    private static Wine W(
        int id,
        string? country = null,
        string? region = null,
        WineColour colour = WineColour.Unknown,
        params string[] grapes) => new()
        {
            Id = id,
            VideoId = "v1",
            RawLabel = "wine",
            NormalizedKey = "k",
            Grape = grapes.Length == 0 ? null : string.Join(" / ", grapes),
            Grapes = [.. grapes.Select((g, i) => new WineGrape { WineId = id, Ordinal = i, Grape = g })],
            Country = country,
            Region = region,
            Colour = colour,
        };

    /// <summary>The real DB has WineGrapes as its own table; here it's flattened back out of the
    /// fixtures so <see cref="FacetQuery.Grapes"/> sees the same two sequences.</summary>
    private static IQueryable<WineGrape> GrapeRows(params Wine[] wines) =>
        wines.SelectMany(w => w.Grapes).AsQueryable();

    private static readonly Wine[] Cellar =
    [
        W(1, "Australia", "Barossa Valley", WineColour.Red, "Shiraz"),
        W(2, "Australia", "Adelaide Hills", WineColour.Red, "Nebbiolo"),
        W(3, "Australia", "Adelaide Hills", WineColour.White, "Chardonnay"),
        W(4, "Italy", "Piedmont", WineColour.Red, "Nebbiolo"),
        W(5, "France", "Rhône", WineColour.Red, "Grenache", "Shiraz", "Mourvèdre"),
    ];

    private static List<RegionFacet> Regions(WineFilter f) =>
        FacetQuery.Finish(FacetQuery.Regions(Cellar.AsQueryable(), f).ToList(), f);

    private static List<FacetValue> Countries(WineFilter f) =>
        FacetQuery.Finish(FacetQuery.Countries(Cellar.AsQueryable(), f).ToList(), f.Country);

    private static List<FacetValue> Grapes(WineFilter f) =>
        FacetQuery.Finish(FacetQuery.Grapes(Cellar.AsQueryable(), GrapeRows(Cellar), f).ToList(), f.Grape);

    private static List<FacetValue> Colours(WineFilter f) =>
        FacetQuery.Finish(
            FacetQuery.Colours(Cellar.AsQueryable(), f).Select(c => new FacetValue(c.Colour.ToString(), c.Count)).ToList(),
            f.Colour?.ToString());

    [Fact]
    public void Regions_narrow_to_the_ones_matching_the_other_filters()
    {
        // The point of the whole exercise: Australian Nebbiolo comes from one region, not 231.
        var regions = Regions(new WineFilter(Country: "Australia", Grape: "Nebbiolo"));

        Assert.Equal([("Adelaide Hills", 1)], regions.Select(r => (r.Value, r.Count)));
    }

    [Fact]
    public void A_dimension_is_counted_with_its_own_filter_dropped_so_the_choice_stays_changeable()
    {
        var grapes = Grapes(new WineFilter(Grape: "Nebbiolo"));

        // Every grape is still on offer, and the counts are the unfiltered ones — had the grape
        // filter applied to its own list this would be the single entry Nebbiolo (2).
        Assert.Equal(
            [("Chardonnay", 1), ("Grenache", 1), ("Mourvèdre", 1), ("Nebbiolo", 2), ("Shiraz", 2)],
            grapes.Select(g => (g.Value, g.Count)).OrderBy(g => g.Value));
    }

    [Fact]
    public void Country_ignores_a_selected_region_so_there_is_a_way_back_out()
    {
        var countries = Countries(new WineFilter(Country: "Italy", Region: "Piedmont"));

        Assert.Equal(["Australia", "France", "Italy"], countries.Select(c => c.Value).OrderBy(c => c));
    }

    [Fact]
    public void Other_dimensions_do_narrow_under_a_selection()
    {
        // Italy drops out entirely: the only Italian wine here is Nebbiolo.
        Assert.Equal([("Australia", 1), ("France", 1)],
            Countries(new WineFilter(Grape: "Shiraz")).Select(c => (c.Value, c.Count)));

        // Four of the five wines are red; two of them are Australian.
        Assert.Equal([("Red", 2), ("White", 1)],
            Colours(new WineFilter(Country: "Australia")).Select(c => (c.Value, c.Count)).OrderBy(c => c.Value));
    }

    [Fact]
    public void Blend_components_each_count_within_the_filter()
    {
        // The Rhône blend is one wine and three grapes; Australia has no Grenache at all.
        var french = Grapes(new WineFilter(Country: "France")).Select(g => (g.Value, g.Count)).OrderBy(g => g.Value);

        Assert.Equal([("Grenache", 1), ("Mourvèdre", 1), ("Shiraz", 1)], french);
        Assert.DoesNotContain("Grenache", Grapes(new WineFilter(Country: "Australia")).Select(g => g.Value));
    }

    [Fact]
    public void A_selected_value_the_other_filters_exclude_is_kept_at_zero()
    {
        // There is no French Nebbiolo. Dropping Nebbiolo from the list would pull the option out from
        // under a <select> that still has it selected, and the control would look self-resetting.
        var grapes = Grapes(new WineFilter(Country: "France", Grape: "Nebbiolo"));

        Assert.Equal(("Nebbiolo", 0), grapes.Select(g => (g.Value, g.Count)).Single(g => g.Value == "Nebbiolo"));

        var regions = Regions(new WineFilter(Country: "Italy", Region: "Barossa Valley"));

        Assert.Equal([("Barossa Valley", 0, "Italy"), ("Piedmont", 1, "Italy")],
            regions.Select(r => (r.Value, r.Count, r.Country)).OrderBy(r => r.Value));
    }

    [Fact]
    public void An_impossible_combination_empties_the_remaining_lists()
    {
        // Nothing left to offer, which is what tells the UI to say "none match" rather than "any".
        Assert.Empty(Regions(new WineFilter(Country: "Italy", Grape: "Chardonnay")));
    }

    /// <summary>Same drop-your-own-filter rule as every other dimension: raising the threshold must
    /// not empty the control that sets it.</summary>
    [Fact]
    public void Enthusiasm_counts_ignore_the_enthusiasm_filter_and_skip_unscored_wines()
    {
        var scored = new[]
        {
            Scored(1, 5), Scored(2, 5), Scored(3, 4), Scored(4, 2),
            W(5, "Australia"),  // no verdict, never scored
        }.AsQueryable();

        var counts = FacetQuery.Enthusiasm(scored, new WineFilter(MinEnthusiasm: 5))
            .ToList()
            .OrderByDescending(c => c.Score)
            .ToList();

        Assert.Equal([(5, 2), (4, 1), (2, 1)], counts.Select(c => (c.Score, c.Count)));
    }

    private static Wine Scored(int id, int score)
    {
        var wine = W(id, "Australia");
        wine.Enthusiasm = score;
        wine.ScoredAt = new DateTime(2026, 7, 28, 0, 0, 0, DateTimeKind.Utc);
        return wine;
    }

    [Fact]
    public void Regions_stay_separate_per_country_when_a_name_is_shared()
    {
        var shared = new[]
        {
            W(1, "Australia", "Coonawarra", WineColour.Red, "Shiraz"),
            W(2, "Chile", "Coonawarra", WineColour.Red, "Carmenère"),
        }.AsQueryable();

        var regions = FacetQuery.Regions(shared, new WineFilter()).ToList();

        Assert.Equal(2, regions.Count);
        Assert.All(regions, r => Assert.Equal(1, r.Count));
    }
}
