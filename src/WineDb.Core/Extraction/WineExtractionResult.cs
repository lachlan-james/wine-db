using System.Text.Json.Serialization;

namespace WineDb.Core.Extraction;

/// <summary>Pass 1 output: the wine lineup as read from a video description.
/// Shape is pinned by <see cref="WineExtractionSchema"/>, so these properties must stay in step
/// with it — the schema is what the model is actually constrained to.</summary>
public sealed class WineExtractionResult
{
    [JsonPropertyName("has_wine_lineup")]
    public bool HasWineLineup { get; set; }

    [JsonPropertyName("wines")]
    public List<ExtractedWine> Wines { get; set; } = [];
}

public sealed class ExtractedWine
{
    [JsonPropertyName("ordinal")]
    public int Ordinal { get; set; }

    /// <summary>Verbatim label, e.g. "2024 Prophet's Rock Pinot Gris".</summary>
    [JsonPropertyName("raw_label")]
    public string RawLabel { get; set; } = "";

    [JsonPropertyName("producer")]
    public string? Producer { get; set; }

    [JsonPropertyName("vintage")]
    public int? Vintage { get; set; }

    [JsonPropertyName("grape")]
    public string? Grape { get; set; }

    /// <summary>One of the <see cref="Entities.WineColour"/> names, lowercased.</summary>
    [JsonPropertyName("colour")]
    public string? Colour { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }

    [JsonPropertyName("price_aud")]
    public decimal? PriceAud { get; set; }

    /// <summary>Start of this wine's segment, from the description's timestamp index.
    /// Null on the older videos that list wines without timestamps.</summary>
    [JsonPropertyName("start_seconds")]
    public int? StartSeconds { get; set; }

    [JsonPropertyName("purchase_url")]
    public string? PurchaseUrl { get; set; }
}
