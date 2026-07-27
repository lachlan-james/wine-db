using System.Text.RegularExpressions;

namespace WineDb.Core.Retail;

/// <summary>Reading Shopify product handles, which are the join key between a wine's purchase link
/// and the retailer's catalogue.
///
/// Handles look like <c>2024-prophets-rock-pinot-gris</c> — vintage first, then producer and wine.
/// That leading vintage is why two thirds of the links captured at ingest now 404: the handle is
/// per-vintage, so it dies the moment that year sells through. <see cref="Base"/> is the handle
/// without it, which is what lets a dead link be re-pointed at the same wine's current release.</summary>
public static partial class RetailHandle
{
    /// <summary>The handle from a product URL on <paramref name="shopHost"/>, or null.
    ///
    /// The host check is not decoration: several of the other shops the channel links to are Shopify
    /// too, so <c>sometimesalways.com.au/products/…</c> parses to a perfectly good handle. Looking
    /// that up in this shop's catalogue would come back missing and get filed as "delisted here",
    /// which reads as "this shop dropped it" when it was never stocked here at all.</summary>
    public static string? FromUrl(string? url, string? shopHost = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        if (shopHost is not null && !SameHost(url, shopHost)) return null;

        var m = ProductPath().Match(url);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static bool SameHost(string url, string shopHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        return string.Equals(Bare(uri.Host), Bare(shopHost), StringComparison.OrdinalIgnoreCase);

        static string Bare(string host) =>
            host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    /// <summary>The handle with its leading vintage removed — the wine's identity across years.</summary>
    public static string Base(string handle) => LeadingVintage().Replace(handle, string.Empty);

    /// <summary>The vintage a handle declares, or null for NV and for handles with no year.</summary>
    public static int? Vintage(string handle)
    {
        var m = LeadingVintage().Match(handle);
        return m.Success && int.TryParse(m.Groups[1].Value, out var year) ? year : null;
    }

    [GeneratedRegex(@"/products/([^/?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProductPath();

    // NV is a vintage statement too — it has to come off, or "nv-billy-button-prosecco" never
    // matches the vintaged release of the same wine.
    [GeneratedRegex(@"^(?:nv|((?:19|20)\d{2}))-", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingVintage();
}
