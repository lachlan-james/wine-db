using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WineDb.Core.Entities;

namespace WineDb.Core.Extraction;

public static partial class WineNormalizer
{
    /// <summary>Lowercased producer|vintage|grape. This is what groups the same bottle across
    /// videos — <see cref="Wine"/> rows are per-mention, not canonical.
    ///
    /// Falls back to the raw label when producer and grape are both missing, so a wine we could
    /// only partly parse still groups with itself rather than colliding with every other unknown.</summary>
    public static string BuildKey(string? producer, int? vintage, string? grape, string rawLabel)
    {
        var parts = new[] { Simplify(producer), vintage?.ToString(CultureInfo.InvariantCulture), Simplify(grape) };

        return parts.All(string.IsNullOrEmpty)
            ? Simplify(rawLabel) ?? string.Empty
            : string.Join('|', parts.Select(p => p ?? string.Empty));
    }

    public static WineColour ParseColour(string? colour) =>
        Enum.TryParse<WineColour>(colour, ignoreCase: true, out var parsed)
            ? parsed
            : WineColour.Unknown;

    /// <summary>Lowercase, strip punctuation and accents, collapse whitespace — so
    /// "Prophet's Rock" and "Prophets Rock" land on the same key.</summary>
    private static string? Simplify(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var decomposed = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        var collapsed = WhitespaceRegex().Replace(builder.ToString(), " ").Trim();
        return collapsed.Length == 0 ? null : collapsed;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
