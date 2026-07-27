using WineDb.Core.Entities;
using WineDb.Core.Retail;

namespace WineDb.Tests;

public class RetailResolverTests
{
    private static RetailListing L(
        string handle, decimal? price = 40m, bool inStock = true, string type = "Wines") => new()
        {
            Handle = handle,
            Title = handle,
            PriceAud = price,
            InStock = inStock,
            ProductType = type,
            Vintage = RetailHandle.Vintage(handle),
            FetchedAt = new DateTime(2026, 7, 27)
        };

    private static RetailResolution Resolve(string? url, params RetailListing[] catalogue) =>
        RetailResolver.Resolve(url, RetailResolver.Index(catalogue));

    [Theory]
    [InlineData("https://www.differentdrop.com/products/2024-prophets-rock-pinot-gris", "2024-prophets-rock-pinot-gris")]
    [InlineData("https://www.differentdrop.com/products/nv-billy-button-prosecco?variant=42", "nv-billy-button-prosecco")]
    [InlineData("https://www.differentdrop.com/collections/reds", null)]
    [InlineData("https://brownfamilywines.com.au/shop", null)]
    [InlineData(null, null)]
    public void Handle_comes_from_the_product_path_only(string? url, string? expected)
    {
        Assert.Equal(expected, RetailHandle.FromUrl(url));
    }

    [Theory]
    [InlineData("2024-felton-road-chardonnay", "felton-road-chardonnay", 2024)]
    [InlineData("nv-bleasdale-sparkling-shiraz", "bleasdale-sparkling-shiraz", null)]
    [InlineData("penfolds-grange", "penfolds-grange", null)]
    public void Vintage_is_stripped_to_get_the_wines_identity_across_years(
        string handle, string expectedBase, int? expectedVintage)
    {
        Assert.Equal(expectedBase, RetailHandle.Base(handle));
        Assert.Equal(expectedVintage, RetailHandle.Vintage(handle));
    }

    [Fact]
    public void An_exact_handle_is_a_price_for_the_wine_as_tasted()
    {
        var r = Resolve("https://x/products/2024-meadowbank-gamay",
            L("2024-meadowbank-gamay", 45m), L("2023-meadowbank-gamay", 42m));

        Assert.Equal(RetailMatch.Exact, r.Match);
        Assert.Equal(45m, r.Listing!.PriceAud);
    }

    [Fact]
    public void A_sold_through_vintage_falls_back_to_the_same_wine_in_another_year()
    {
        // Two thirds of the links captured at ingest are in this state.
        var r = Resolve("https://x/products/2023-meadowbank-gamay", L("2024-meadowbank-gamay", 45m));

        Assert.Equal(RetailMatch.DifferentVintage, r.Match);
        Assert.Equal(2024, r.Listing!.Vintage);
    }

    [Fact]
    public void The_fallback_prefers_something_buyable_over_a_newer_sold_out_vintage()
    {
        var r = Resolve("https://x/products/2021-felton-road-chardonnay",
            L("2025-felton-road-chardonnay", 89m, inStock: false),
            L("2024-felton-road-chardonnay", 85m, inStock: true));

        Assert.True(r.Listing!.InStock);
        Assert.Equal(2024, r.Listing.Vintage);
    }

    [Fact]
    public void The_fallback_takes_the_newest_when_nothing_is_in_stock()
    {
        var r = Resolve("https://x/products/2021-felton-road-chardonnay",
            L("2023-felton-road-chardonnay", 80m, inStock: false),
            L("2025-felton-road-chardonnay", 89m, inStock: false));

        Assert.Equal(2025, r.Listing!.Vintage);
    }

    [Fact]
    public void A_wine_that_left_the_catalogue_is_delisted_not_matched()
    {
        var r = Resolve("https://x/products/2023-worlds-apart-blue-eyes-gamay", L("2024-meadowbank-gamay"));

        Assert.Equal(RetailMatch.Delisted, r.Match);
        Assert.Null(r.Listing);
    }

    [Fact]
    public void A_link_that_is_not_a_product_page_resolves_to_nothing_rather_than_delisted()
    {
        // Delisted means "we know this shop dropped it". A winery's own site is not that.
        var r = Resolve("https://brownfamilywines.com.au/shop", L("2024-meadowbank-gamay"));

        Assert.Equal(RetailMatch.None, r.Match);
    }

    [Fact]
    public void Another_shops_shopify_link_is_not_this_shops_business()
    {
        // sometimesalways.com.au is Shopify too, so its URLs parse to a valid-looking handle. Without
        // the host check those 162 wines get reported as "Different Drop dropped it", which is a lie.
        var index = RetailResolver.Index([L("2024-meadowbank-gamay")]);

        var elsewhere = RetailResolver.Resolve(
            "https://sometimesalways.com.au/products/2023-some-other-gamay", index, "www.differentdrop.com");
        Assert.Equal(RetailMatch.None, elsewhere.Match);

        // Same path on the shop we actually synced is a real delisting.
        var here = RetailResolver.Resolve(
            "https://www.differentdrop.com/products/2023-some-other-gamay", index, "www.differentdrop.com");
        Assert.Equal(RetailMatch.Delisted, here.Match);
    }

    [Fact]
    public void The_www_prefix_does_not_decide_whether_a_link_is_ours()
    {
        var index = RetailResolver.Index([L("2024-meadowbank-gamay", 45m)]);

        foreach (var url in new[]
                 {
                     "https://www.differentdrop.com/products/2024-meadowbank-gamay",
                     "https://differentdrop.com/products/2024-meadowbank-gamay"
                 })
        {
            Assert.Equal(RetailMatch.Exact, RetailResolver.Resolve(url, index, "differentdrop.com").Match);
            Assert.Equal(RetailMatch.Exact, RetailResolver.Resolve(url, index, "www.differentdrop.com").Match);
        }
    }

    [Fact]
    public void Mixed_packs_are_never_matched_so_a_six_pack_price_cannot_land_on_a_bottle()
    {
        // "Lambert Wines Tasting Pack" is $149 and shares a producer with the bottles.
        var r = Resolve("https://x/products/2022-lambert-tasting-pack",
            L("2024-lambert-tasting-pack", 149m, type: "Mixed Packs"));

        Assert.Equal(RetailMatch.Delisted, r.Match);
        Assert.Null(r.Listing);
    }

    [Fact]
    public void Handle_case_does_not_decide_the_match()
    {
        var r = Resolve("https://x/products/2024-Meadowbank-Gamay", L("2024-meadowbank-gamay", 45m));

        Assert.Equal(RetailMatch.Exact, r.Match);
    }
}
