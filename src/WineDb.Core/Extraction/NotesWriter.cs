using System.Text.Json;
using WineDb.Core.Entities;

namespace WineDb.Core.Extraction;

/// <summary>Applies a pass 2 result to a wine. Deliberately pure — the caller owns the DbContext
/// and decides when to save, so this is unit-testable without a database.</summary>
public static class NotesWriter
{
    /// <summary>Sanity bound on a revealed price. Bottle Shock pours bottles, not investments;
    /// anything outside this is a mis-read of the transcript, not a bargain.</summary>
    private const decimal MaxPlausiblePriceAud = 5000m;

    public static void Apply(Wine wine, NotesExtractionResult result, DateTime now)
    {
        wine.TastingNotes = Clean(result.TastingNotes);
        wine.Verdict = Clean(result.Verdict);
        wine.Descriptors = SerializeDescriptors(result.Descriptors);

        // Stamped even when the model found nothing, so an empty segment is not paid for twice.
        // A re-run needs --force.
        wine.NotesExtractedAt = now;

        // A price said aloud after the reveal is the strongest evidence we get, and it beats the
        // Inferred price pass 1 may have taken from the description. A guess is not evidence at
        // all — the whole format is people guessing prices — so it is dropped on the floor.
        if (IsRevealedPrice(result))
        {
            wine.PriceAud = result.PriceAud;
            wine.PriceConfidence = PriceConfidence.Stated;
        }
    }

    public static bool IsRevealedPrice(NotesExtractionResult result) =>
        string.Equals(result.PriceBasis, NotesExtractionSchema.Revealed, StringComparison.OrdinalIgnoreCase)
        && result.PriceAud is > 0 and <= MaxPlausiblePriceAud;

    /// <summary>Descriptors are stored as a JSON array — trimmed, lowercased and de-duplicated, so
    /// the UI can build chips and facet counts without cleaning them again.</summary>
    public static string? SerializeDescriptors(IEnumerable<string>? descriptors)
    {
        var cleaned = (descriptors ?? [])
            .Select(d => d?.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct(StringComparer.Ordinal)
            .Take(NotesExtractionSchema.MaxDescriptors)
            .ToList();

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned);
    }

    private static string? Clean(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
