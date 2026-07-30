using System.Text.Json.Serialization;

namespace WineDb.Core.Extraction;

/// <summary>Pass 3 output: one verdict turned into a sortable score plus the qualities the number
/// cannot carry. Shape is pinned by <see cref="VerdictScoringSchema"/> — keep the two in step.</summary>
public sealed class VerdictScoringResult
{
    /// <summary>0-5, per the rubric in <see cref="VerdictScoringPrompt"/>.</summary>
    [JsonPropertyName("enthusiasm")]
    public int Enthusiasm { get; set; }

    [JsonPropertyName("unanimous")]
    public bool Unanimous { get; set; }

    /// <summary>Deliberately orthogonal to the score, not a low one.</summary>
    [JsonPropertyName("divisive")]
    public bool Divisive { get; set; }

    [JsonPropertyName("best_of_flight")]
    public bool BestOfFlight { get; set; }

    [JsonPropertyName("would_buy")]
    public bool WouldBuy { get; set; }

    [JsonPropertyName("cellarworthy")]
    public bool Cellarworthy { get; set; }
}
