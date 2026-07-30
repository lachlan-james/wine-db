using System.Text.Json;
using WineDb.Core.Entities;

namespace WineDb.Core.Extraction;

/// <summary>Applies a pass 3 result to a wine. Pure, like <see cref="NotesWriter"/> — the caller
/// owns the DbContext and decides when to save.</summary>
public static class VerdictScoreWriter
{
    public static void Apply(Wine wine, VerdictScoringResult result, DateTime now)
    {
        wine.Enthusiasm = Math.Clamp(result.Enthusiasm, VerdictScoringSchema.MinScore, VerdictScoringSchema.MaxScore);
        wine.EnthusiasmFlags = ToFlags(result);

        // Stamped even on a 0, so a re-run does not pay for the same wine again. --force re-scores.
        wine.ScoredAt = now;
    }

    public static EnthusiasmFlags ToFlags(VerdictScoringResult result)
    {
        var flags = EnthusiasmFlags.None;

        if (result.Unanimous)
        {
            flags |= EnthusiasmFlags.Unanimous;
        }

        if (result.Divisive)
        {
            flags |= EnthusiasmFlags.Divisive;
        }

        if (result.BestOfFlight)
        {
            flags |= EnthusiasmFlags.BestOfFlight;
        }

        if (result.WouldBuy)
        {
            flags |= EnthusiasmFlags.WouldBuy;
        }

        if (result.Cellarworthy)
        {
            flags |= EnthusiasmFlags.Cellarworthy;
        }

        return flags;
    }

    /// <summary>Descriptors are stored as a JSON array; pass 3 wants them as a list. A row that
    /// never got descriptors is simply scored on the verdict alone.</summary>
    public static IReadOnlyList<string> ParseDescriptors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
