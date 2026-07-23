using System.Text.Json;

namespace WineDb.Core.Extraction;

/// <summary>The json_schema the model is constrained to for pass 1.
///
/// Every object sets <c>additionalProperties: false</c> and lists every property in
/// <c>required</c> — the API rejects schemas that don't, and it means a field the model has no
/// answer for comes back as an explicit null rather than being silently absent.</summary>
public static class WineExtractionSchema
{
    public static readonly string[] Colours =
        ["red", "white", "rose", "sparkling", "orange", "fortified", "unknown"];

    public static IReadOnlyDictionary<string, JsonElement> Build()
    {
        var schema = new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { "has_wine_lineup", "wines" },
            properties = new
            {
                has_wine_lineup = new
                {
                    type = "boolean",
                    description = "True if the description lists wines tasted in the video. "
                                  + "False for educational, vlog or travel videos with no lineup."
                },
                wines = new
                {
                    type = "array",
                    description = "The wines, in the order they appear. Empty when has_wine_lineup is false.",
                    items = new
                    {
                        type = "object",
                        additionalProperties = false,
                        required = new[]
                        {
                            "ordinal", "raw_label", "producer", "vintage", "grape", "colour",
                            "region", "country", "price_aud", "start_seconds", "purchase_url"
                        },
                        properties = new
                        {
                            ordinal = new { type = "integer", description = "1-based position in the lineup." },
                            raw_label = new
                            {
                                type = "string",
                                description = "The wine exactly as written in the description, verbatim."
                            },
                            producer = new { type = new[] { "string", "null" }, description = "Winery name only." },
                            vintage = new { type = new[] { "integer", "null" }, description = "Four-digit year, null for non-vintage." },
                            grape = new
                            {
                                type = new[] { "string", "null" },
                                description = "Grape variety, or the blend if stated. Null if not determinable."
                            },
                            colour = new { type = "string", @enum = Colours },
                            region = new { type = new[] { "string", "null" }, description = "Wine region, e.g. Central Otago." },
                            country = new { type = new[] { "string", "null" } },
                            price_aud = new
                            {
                                type = new[] { "number", "null" },
                                description = "Only when a price for THIS wine is stated in the description. "
                                              + "Never infer from a range covering the whole lineup."
                            },
                            start_seconds = new
                            {
                                type = new[] { "integer", "null" },
                                description = "Seconds into the video from the timestamp index. "
                                              + "Null when the description has no timestamps."
                            },
                            purchase_url = new { type = new[] { "string", "null" } }
                        }
                    }
                }
            }
        };

        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            JsonSerializer.Serialize(schema))!;
    }
}
