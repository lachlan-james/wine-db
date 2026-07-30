using WineDb.Api;
using WineDb.Core.Entities;

namespace WineDb.Tests;

/// <summary>The filter/sort predicates are pure IQueryable composition, so they can be exercised
/// against a list here and still be the exact expressions EF translates against SQL Server.</summary>
public class WineQueryTests
{
    private static Wine W(
        int id,
        string label = "wine",
        string? grape = null,
        string? country = null,
        WineColour colour = WineColour.Unknown,
        decimal? price = null,
        decimal? videoPrice = null,
        bool? inStock = null,
        string? notes = null,
        string? descriptors = null,
        int? vintage = null,
        DateTime? published = null,
        int? enthusiasm = null) => new()
        {
            Id = id,
            VideoId = "v1",
            RawLabel = label,
            NormalizedKey = "k",
            Grape = grape,
            Country = country,
            Colour = colour,
            // `price` is the shop's, which is the one the list column shows and therefore the one the
            // filter and sort act on. `videoPrice` is what was said out loud — detail panel only.
            RetailPriceAud = price,
            RetailInStock = inStock,
            PriceAud = videoPrice,
            TastingNotes = notes,
            Descriptors = descriptors,
            Vintage = vintage,
            Enthusiasm = enthusiasm,
            ScoredAt = enthusiasm == null ? null : new DateTime(2026, 7, 28, 0, 0, 0, DateTimeKind.Utc),
            Video = new Video { Id = "v1", Title = "t", PublishedAt = published },
        };

    private static List<Wine> Filter(WineFilter f, params Wine[] wines) =>
        WineQuery.Apply(wines.AsQueryable(), f).ToList();

    [Fact]
    public void Search_matches_tasting_notes_and_descriptors_not_just_the_label()
    {
        var byNotes = W(1, notes: "aromas of lychee and banana");
        var byDescriptor = W(2, descriptors: "[\"lychee\",\"citrus\"]");
        // Case-insensitivity comes from the database collation, not from this expression, so the
        // fixture stays lowercase — LINQ-to-objects Contains is ordinal. Verified against the live
        // DB: "lychee", "Lychee" and "LYCHEE" all return the same 10 rows.
        var byLabel = W(3, label: "2023 lychee hill riesling");
        var miss = W(4, notes: "flinty and taut");

        var result = Filter(new WineFilter(Search: "lychee"), byNotes, byDescriptor, byLabel, miss);

        Assert.Equal([1, 2, 3], result.Select(w => w.Id));
    }

    [Fact]
    public void Price_filter_excludes_unpriced_wines_rather_than_treating_them_as_zero()
    {
        var result = Filter(new WineFilter(MinPrice: 20), W(1, price: 50), W(2, price: null), W(3, price: 10));

        Assert.Equal([1], result.Select(w => w.Id));
    }

    [Fact]
    public void Price_filter_reads_the_shop_price_not_the_one_said_on_the_video()
    {
        // The list column is the shop's current price, so the range has to filter that. The two are
        // different things — 62 wines have a spoken price against 580 with a shop price — and a range
        // spanning both would be a range over two incompatible numbers.
        var result = Filter(
            new WineFilter(MinPrice: 40),
            W(1, price: 50, videoPrice: 10),   // cheap on the video, $50 to buy: matches
            W(2, price: 10, videoPrice: 90),   // talked up on the video, $10 to buy: does not
            W(3, price: null, videoPrice: 99)); // no shop price at all: never matches

        Assert.Equal([1], result.Select(w => w.Id));
    }

    [Fact]
    public void Filters_combine_as_and()
    {
        var result = Filter(
            new WineFilter(Colour: WineColour.Red, Country: "Australia", HasNotes: true),
            W(1, colour: WineColour.Red, country: "Australia", notes: "n"),
            W(2, colour: WineColour.Red, country: "France", notes: "n"),
            W(3, colour: WineColour.White, country: "Australia", notes: "n"),
            W(4, colour: WineColour.Red, country: "Australia", notes: null));

        Assert.Equal([1], result.Select(w => w.Id));
    }

    [Fact]
    public void In_stock_filter_never_claims_an_unresolved_wine_is_sold_out()
    {
        // RetailInStock is null for a wine we never matched to a listing. That is "we don't know",
        // which belongs in neither branch — a wine with no shop link is not out of stock.
        var wines = new[]
        {
            W(1, price: 40, inStock: true),
            W(2, price: 40, inStock: false),
            W(3, price: null, inStock: null),
        };

        Assert.Equal([1], Filter(new WineFilter(InStock: true), wines).Select(w => w.Id));
        Assert.Equal([2], Filter(new WineFilter(InStock: false), wines).Select(w => w.Id));
        Assert.Equal([1, 2, 3], Filter(new WineFilter(), wines).Select(w => w.Id));
    }

    [Fact]
    public void ParseFilter_ignores_blank_and_unrecognised_values()
    {
        var f = WineQuery.ParseFilter(" ", "not-a-colour", "  Shiraz ", null, null, null, null, null, null);

        Assert.Null(f.Search);
        Assert.Null(f.Colour);
        Assert.Equal("Shiraz", f.Grape);
    }

    [Fact]
    public void ParseFilter_accepts_colour_case_insensitively()
    {
        Assert.Equal(WineColour.Sparkling,
            WineQuery.ParseFilter(null, "sparkling", null, null, null, null, null, null, null).Colour);
    }

    [Theory]
    [InlineData("price")]
    [InlineData("vintage")]
    public void Sorting_puts_missing_values_last(string sort)
    {
        var wines = new[] { W(1, price: null, vintage: null), W(2, price: 30, vintage: 2020) };

        var result = WineQuery.Sort(wines.AsQueryable(), sort).ToList();

        Assert.Equal([2, 1], result.Select(w => w.Id));
    }

    [Fact]
    public void Default_sort_is_newest_video_first_and_unknown_keys_fall_back_to_it()
    {
        var wines = new[]
        {
            W(1, published: new DateTime(2024, 1, 1)),
            W(2, published: new DateTime(2026, 1, 1)),
        };

        Assert.Equal([2, 1], WineQuery.Sort(wines.AsQueryable(), null).Select(w => w.Id));
        Assert.Equal([2, 1], WineQuery.Sort(wines.AsQueryable(), "nonsense").Select(w => w.Id));
    }

    [Theory]
    [InlineData(null, null, 1, WineQuery.DefaultPageSize)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 5000, 1, WineQuery.MaxPageSize)]
    [InlineData(4, 25, 4, 25)]
    public void Paging_is_clamped_to_a_sane_range(int? page, int? pageSize, int expectedPage, int expectedSize)
    {
        Assert.Equal((expectedPage, expectedSize), WineQuery.ClampPaging(page, pageSize));
    }

    [Fact]
    public void An_enthusiasm_filter_means_scored_at_least_this_well_not_unscored_too()
    {
        // Null is "we never asked" — 136 wines have no verdict to score. Sweeping them into "3 and
        // up" would be inventing a judgement; sweeping them out of "0 and up" would be the same
        // mistake pointed the other way, which is why the filter tests the null explicitly.
        var loved = W(1, enthusiasm: 5);
        var fine = W(2, enthusiasm: 3);
        var poor = W(3, enthusiasm: 1);
        var unscored = W(4);

        Assert.Equal([1, 2], Filter(new WineFilter(MinEnthusiasm: 3), loved, fine, poor, unscored).Select(w => w.Id));
        Assert.Equal([1, 2, 3], Filter(new WineFilter(MinEnthusiasm: 0), loved, fine, poor, unscored).Select(w => w.Id));
    }

    [Fact]
    public void An_enthusiasm_sort_excludes_unscored_wines_rather_than_ordering_them_last()
    {
        var wines = new[] { W(1, enthusiasm: 4), W(2), W(3, enthusiasm: 5) };

        var scoped = WineQuery.ScopeToSort(wines.AsQueryable(), "enthusiasm");
        Assert.Equal([1, 3], scoped.Select(w => w.Id).Order());

        // Every other sort leaves the set alone: an unscored wine is a perfectly good wine.
        Assert.Equal(3, WineQuery.ScopeToSort(wines.AsQueryable(), "price").Count());
        Assert.Equal(3, WineQuery.ScopeToSort(wines.AsQueryable(), null).Count());
    }

    [Fact]
    public void Most_loved_sorts_high_to_low_then_newest_first()
    {
        var wines = new[]
        {
            W(1, enthusiasm: 4, published: new DateTime(2024, 1, 1)),
            W(2, enthusiasm: 5, published: new DateTime(2023, 1, 1)),
            W(3, enthusiasm: 5, published: new DateTime(2026, 1, 1)),
        };

        Assert.Equal([3, 2, 1], WineQuery.Sort(wines.AsQueryable(), "enthusiasm").Select(w => w.Id));
        Assert.Equal([1, 3, 2], WineQuery.Sort(wines.AsQueryable(), "enthusiasm-asc").Select(w => w.Id));
    }

    [Fact]
    public void Enthusiasm_out_of_range_is_clamped_rather_than_rejected()
    {
        // A browse UI, so a hand-edited query string narrows to the top of the scale instead of 400ing.
        Assert.Equal(5, ParsedFilter(minEnthusiasm: 9).MinEnthusiasm);
        Assert.Equal(0, ParsedFilter(minEnthusiasm: -1).MinEnthusiasm);
        Assert.Null(ParsedFilter(minEnthusiasm: null).MinEnthusiasm);
    }

    private static WineFilter ParsedFilter(int? minEnthusiasm) =>
        WineQuery.ParseFilter(null, null, null, null, null, null, null, null, null, minEnthusiasm);

    [Fact]
    public void Grouping_is_refused_when_the_key_is_only_a_producer()
    {
        // "unico zelo||" groups six unrelated wines; without vintage or grape the key means nothing.
        Assert.False(WineQuery.IsGroupableKey(vintage: null, grape: null));
        Assert.True(WineQuery.IsGroupableKey(vintage: 2022, grape: null));
        Assert.True(WineQuery.IsGroupableKey(vintage: null, grape: "Shiraz"));
    }

    [Fact]
    public void Descriptors_survive_a_malformed_json_row()
    {
        Assert.Equal(["citrus", "flint"], Dto.ParseDescriptors("[\"citrus\",\"flint\"]"));
        Assert.Empty(Dto.ParseDescriptors("not json"));
        Assert.Empty(Dto.ParseDescriptors(null));
    }

    [Fact]
    public void Watch_url_is_null_without_a_timestamp()
    {
        Assert.Equal("https://www.youtube.com/watch?v=abc&t=47s", Dto.WatchUrl("abc", 47));
        Assert.Null(Dto.WatchUrl("abc", null));
    }
}
