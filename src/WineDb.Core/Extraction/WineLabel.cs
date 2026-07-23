using System.Text.RegularExpressions;
using WineDb.Core.Parsing;

namespace WineDb.Core.Extraction;

/// <summary>Decides the label a wine is displayed under.
///
/// The timestamp index is the best source: entries like
/// <c>00:35 - Wine #1: 2022 Kir Yianni Assyrtiko Amyndeon PGI</c> carry the full name. The model
/// was sometimes picking the equally-verbatim <c>BUY THE WINES:</c> line instead, which is a URL.
/// Rather than rely on the prompt alone, the index label wins whenever one matches — it needs no
/// model call and cannot drift.</summary>
public static partial class WineLabel
{
    public static string Resolve(
        string modelLabel, int? startSeconds, IReadOnlyList<TimestampEntry> entries)
    {
        // Prefer the model's own label, merely tidied. It agrees with the Producer/Vintage/Grape
        // columns, and the index sometimes disagrees with the BUY THE WINES line about a vintage —
        // taking the index wholesale would leave RawLabel contradicting Vintage.
        var tidied = Tidy(modelLabel);
        if (tidied.Length > 0)
        {
            return tidied;
        }

        // Nothing survived, so the model gave us a bare URL. The index is the only other source.
        if (startSeconds is { } start)
        {
            var entry = entries.FirstOrDefault(e => e.Seconds == start);
            if (entry is not null)
            {
                var fromIndex = Tidy(entry.Label);
                if (fromIndex.Length > 0)
                {
                    return fromIndex;
                }
            }
        }

        return string.Empty;
    }

    /// <summary>Fallback for wines with no usable label at all — compose one from the fields the
    /// model did get right.</summary>
    public static string Compose(int? vintage, string? producer, string? grape, string fallback)
    {
        var parts = new[] { vintage?.ToString(), producer, grape }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToArray();

        return parts.Length > 0 ? string.Join(' ', parts) : fallback;
    }

    /// <summary>Strips the lineup numbering ("Wine #3:", "#3 -") and any URL, leaving the name.</summary>
    public static string Tidy(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return string.Empty;
        }

        var text = UrlRegex().Replace(label, " ");
        text = NumberingRegex().Replace(text, string.Empty);
        text = WhitespaceRegex().Replace(text, " ").Trim().Trim('-', ':', '–').Trim();

        return text;
    }

    public static bool LooksLikeUrl(string? label) =>
        !string.IsNullOrEmpty(label) && label.Contains("http", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    /// <summary>Leading "Wine #3:", "Wine 3 -", "#3 -" and similar.
    ///
    /// The number must be introduced by "wine" or "#". Matching bare leading digits would eat the
    /// vintage off "2022 Domaine la Remejeanne", which is most labels.</summary>
    [GeneratedRegex(@"^\s*(?:wine\s*#?\s*\d+|#\s*\d+)\s*[-:–—]?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex NumberingRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
