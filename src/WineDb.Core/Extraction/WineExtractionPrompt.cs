using System.Text;
using WineDb.Core.Parsing;

namespace WineDb.Core.Extraction;

/// <summary>Builds the pass 1 prompt. Kept here rather than in the command so the prompt is
/// versioned next to the schema it has to satisfy.</summary>
public static class WineExtractionPrompt
{
    /// <summary>Stable across every request in a batch, so it sits in the system block.</summary>
    public const string System = """
        You read YouTube video descriptions from the Bottle Shock wine channel and extract the
        lineup of wines tasted in the video.

        The description formats vary across the back catalogue. A lineup may appear under
        "BUY THE WINES:", under "Links to Wine:", or as bare "Producer Name - <url>" lines with no
        heading at all. A "TIMESTAMPS" or "Timestamps:" section, when present, maps each wine to a
        point in the video.

        Rules:
        - Roughly half of these videos are educational explainers, travel vlogs or shorts with no
          wines at all. For those, return has_wine_lineup false and an empty wines array. Do not
          invent wines from prose that merely mentions grapes or regions.
        - raw_label is the wine's name. When the timestamp index names the wine, use that name —
          it is the best source. Never put a URL in raw_label, and drop lineup numbering such as
          "Wine #3:" from the front of it. If the description identifies a wine only by product
          URL, read the name out of the slug.
        - The product URL slug independently encodes vintage, producer and grape
          (e.g. .../products/2024-prophets-rock-pinot-gris). Use it to confirm or complete fields
          the label leaves ambiguous.
        - start_seconds comes from the timestamp index, converted to seconds. Match index entries
          to wines by label. Entries like "Introduction!", "Group Chat!" or "Wine Of The Week!" are
          not wines. If there is no timestamp index, every start_seconds is null.
        - Set price_aud only when the description states a price for that specific wine. A range
          covering the whole lineup ("all between $52 and $95") is not a per-wine price.
        - Infer colour from the grape where you confidently can, otherwise "unknown".
        - Leave a field null rather than guessing. Null is a useful answer; a wrong producer is not.
        """;

    public static string BuildUserContent(string videoTitle, string? rawDescription)
    {
        var cleaned = DescriptionCleaner.Clean(rawDescription);

        var builder = new StringBuilder();
        builder.Append("<video_title>").Append(videoTitle).Append("</video_title>\n\n");
        builder.Append("<description>\n").Append(cleaned).Append("\n</description>");

        // The parsed index is handed over already converted to seconds so the model isn't doing
        // mm:ss arithmetic — it only has to match labels to wines.
        var entries = TimestampIndex.Parse(cleaned);
        if (entries.Count > 0)
        {
            builder.Append("\n\n<timestamp_index_seconds>\n");
            foreach (var entry in entries)
            {
                builder.Append(entry.Seconds).Append(" = ").Append(entry.Label).Append('\n');
            }

            builder.Append("</timestamp_index_seconds>");
        }

        return builder.ToString();
    }
}
