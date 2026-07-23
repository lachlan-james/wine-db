using System.Text.Json.Serialization;

namespace WineDb.Core.Extraction;

/// <summary>Pass 2 output: what the tasters said about one wine, read from its transcript slice.
/// Shape is pinned by <see cref="NotesExtractionSchema"/> — keep the two in step.</summary>
public sealed class NotesExtractionResult
{
    /// <summary>Null when the slice contains no discussion of the wine.</summary>
    [JsonPropertyName("tasting_notes")]
    public string? TastingNotes { get; set; }

    [JsonPropertyName("descriptors")]
    public List<string> Descriptors { get; set; } = [];

    [JsonPropertyName("verdict")]
    public string? Verdict { get; set; }

    [JsonPropertyName("price_aud")]
    public decimal? PriceAud { get; set; }

    /// <summary>One of <see cref="NotesExtractionSchema.PriceBases"/>. Only "revealed" is worth
    /// writing to the database — these are blind tastings, so guessing the price aloud is part of
    /// the format and most numbers in a slice are guesses.</summary>
    [JsonPropertyName("price_basis")]
    public string? PriceBasis { get; set; }
}
