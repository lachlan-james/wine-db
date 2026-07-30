using System.Text.Json;
using System.Text.RegularExpressions;

namespace WineDb.Core.Parsing;

/// <summary>Repairs text that carries literal <c>—</c> escape sequences instead of the
/// characters they stand for. The notes writer unescaped some JSON string payloads and not others,
/// so a handful of rows read "Mixed reception — one taster found it a delight" in the UI.
///
/// Deterministic and idempotent: once decoded there is nothing left to match.</summary>
public static partial class TextUnescaper
{
    /// <summary>Decodes <c>\uXXXX</c> sequences. A backslash-u that is not followed by four hex
    /// digits is left exactly as it is — it is a literal backslash in the tasters' words, not a
    /// half-written escape.</summary>
    public static string? Unescape(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("\\u", StringComparison.Ordinal))
        {
            return text;
        }

        return EscapeRegex().Replace(
            text,
            m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
    }

    /// <summary>Descriptors are stored as a JSON array, so the repair has to happen inside the
    /// array elements and the result has to be re-serialized — decoding the raw column text would
    /// turn a legitimately escaped character into a broken document.</summary>
    public static string? UnescapeJsonArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        List<string>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<string>>(json);
        }
        catch (JsonException)
        {
            // Not an array we wrote. Leave it alone rather than guess.
            return json;
        }

        if (items is null || items.Count == 0)
        {
            return json;
        }

        var repaired = items.Select(i => Unescape(i) ?? i).ToList();
        return repaired.SequenceEqual(items, StringComparer.Ordinal)
            ? json
            : JsonSerializer.Serialize(repaired);
    }

    public static bool NeedsRepair(string? text) =>
        text is not null && EscapeRegex().IsMatch(text);

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")]
    private static partial Regex EscapeRegex();
}
