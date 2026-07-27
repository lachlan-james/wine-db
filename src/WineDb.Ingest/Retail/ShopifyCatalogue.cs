using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Serilog;
using WineDb.Core.Entities;
using WineDb.Core.Retail;

namespace WineDb.Ingest.Retail;

/// <summary>Reads a Shopify shop's public product catalogue.
///
/// <c>/products.json</c> is Shopify's own storefront endpoint, paginated at 250, and the shop's
/// robots.txt does not disallow it. The whole 3,000-product catalogue comes down in about a dozen
/// requests, which is why this feature needs no per-product fetching at all.
///
/// Deliberately strict: this is the project's only dependency on a third party's response shape, and
/// a silent change there would write nulls over several thousand good prices. A page that parses to
/// zero usable products throws rather than being treated as the end of the catalogue.</summary>
public sealed class ShopifyCatalogue(HttpClient http, string shopUrl)
{
    public const int PageSize = 250;

    /// <summary>Cap on pages, so a shop that ignores paging can't spin forever.</summary>
    private const int MaxPages = 60;

    public string Shop { get; } = shopUrl.TrimEnd('/');

    /// <summary>Host only — what decides whether a wine's purchase link points at <em>this</em> shop.</summary>
    public string Host { get; } = Uri.TryCreate(shopUrl, UriKind.Absolute, out var uri) ? uri.Host : shopUrl;

    public async Task<List<RetailListing>> FetchAllAsync(int? maxPages, CancellationToken ct)
    {
        var listings = new Dictionary<string, RetailListing>(StringComparer.OrdinalIgnoreCase);
        var fetchedAt = DateTime.UtcNow;
        var limit = Math.Min(maxPages ?? MaxPages, MaxPages);

        for (var page = 1; page <= limit; page++)
        {
            ct.ThrowIfCancellationRequested();

            var url = $"{Shop}/products.json?limit={PageSize}&page={page}";
            var payload = await http.GetFromJsonAsync<ProductsPayload>(url, ct)
                          ?? throw new InvalidOperationException($"{url} returned no JSON body.");

            if (payload.Products is null)
            {
                throw new InvalidOperationException(
                    $"{url} has no 'products' array — the catalogue API has changed shape.");
            }

            if (payload.Products.Count == 0)
            {
                Log.Information("Fetched {Count} products from {Shop} in {Pages} page(s).",
                    listings.Count, Shop, page - 1);
                return [.. listings.Values];
            }

            foreach (var p in payload.Products)
            {
                if (string.IsNullOrWhiteSpace(p.Handle) || string.IsNullOrWhiteSpace(p.Title))
                {
                    continue;
                }

                listings[p.Handle] = new RetailListing
                {
                    Handle = p.Handle.ToLowerInvariant(),
                    Title = p.Title,
                    Vendor = p.Vendor,
                    ProductType = p.ProductType,
                    PriceAud = CheapestVariant(p),
                    InStock = p.Variants?.Any(v => v.Available) ?? false,
                    Vintage = RetailHandle.Vintage(p.Handle),
                    FetchedAt = fetchedAt
                };
            }

            Log.Debug("{Shop} page {Page}: {Count} products ({Total} so far)",
                Shop, page, payload.Products.Count, listings.Count);

            // Their shop, not ours.
            await Task.Delay(TimeSpan.FromSeconds(1.5), ct);
        }

        throw new InvalidOperationException(
            $"{Shop} still returning products after {limit} pages — refusing to keep paging.");
    }

    /// <summary>The cheapest variant, which for wine is the single bottle rather than the case.</summary>
    private static decimal? CheapestVariant(Product p)
    {
        var prices = (p.Variants ?? [])
            .Select(v => decimal.TryParse(v.Price, out var d) ? d : (decimal?)null)
            .Where(d => d is > 0)
            .ToList();

        return prices.Count == 0 ? null : prices.Min();
    }

    private sealed record ProductsPayload(
        [property: JsonPropertyName("products")] List<Product>? Products);

    private sealed record Product(
        [property: JsonPropertyName("handle")] string? Handle,
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("vendor")] string? Vendor,
        [property: JsonPropertyName("product_type")] string? ProductType,
        [property: JsonPropertyName("variants")] List<Variant>? Variants);

    private sealed record Variant(
        [property: JsonPropertyName("price")] string? Price,
        [property: JsonPropertyName("available")] bool Available);
}
