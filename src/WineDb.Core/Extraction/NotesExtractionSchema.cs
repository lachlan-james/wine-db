using System.Text.Json;

namespace WineDb.Core.Extraction;

/// <summary>The json_schema the model is constrained to for pass 2.
///
/// Same rules as pass 1: <c>additionalProperties: false</c> everywhere and every property listed in
/// <c>required</c>, or the API rejects the schema. Nullable fields are <c>["string", "null"]</c>,
/// so "nothing to say" arrives as an explicit null rather than a missing key.</summary>
public static class NotesExtractionSchema
{
    /// <summary>Where a price in the slice came from. The blind-tasting format means a number is
    /// far more likely to be a guess than the real price, so the model has to say which.</summary>
    public static readonly string[] PriceBases = ["revealed", "guess", "none"];

    public const string Revealed = "revealed";

    /// <summary>Enough for a few sentences and a handful of descriptors; a longer answer is padding.
    /// Enforced in the prompt and again by <see cref="NotesWriter"/> — <em>not</em> in the schema,
    /// because structured outputs reject <c>maxItems</c> on an array
    /// ("For 'array' type, property 'maxItems' is not supported").</summary>
    public const int MaxDescriptors = 8;

    public static IReadOnlyDictionary<string, JsonElement> Build()
    {
        var schema = new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { "tasting_notes", "descriptors", "verdict", "price_aud", "price_basis" },
            properties = new
            {
                tasting_notes = new
                {
                    type = new[] { "string", "null" },
                    description = "One to three sentences on what the tasters said about this wine — "
                                  + "aroma, palate, structure. Null if the segment never discusses it."
                },
                descriptors = new
                {
                    type = "array",
                    description = $"At most {MaxDescriptors} short lowercase tasting terms actually "
                                  + "used, e.g. \"citrus\", \"high acid\", \"brambly fruit\". "
                                  + "Empty if nothing concrete was said.",
                    items = new { type = "string" }
                },
                verdict = new
                {
                    type = new[] { "string", "null" },
                    description = "One short sentence on how well received the wine was. "
                                  + "Null when there is no clear view."
                },
                price_aud = new
                {
                    type = new[] { "number", "null" },
                    description = "The wine's actual price in AUD, only when it is revealed. "
                                  + "Null whenever price_basis is not \"revealed\"."
                },
                price_basis = new
                {
                    type = "string",
                    @enum = PriceBases,
                    description = "\"revealed\" only when the real price is disclosed. \"guess\" when "
                                  + "the numbers heard are the tasters guessing. \"none\" when no price "
                                  + "is mentioned."
                }
            }
        };

        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            JsonSerializer.Serialize(schema))!;
    }
}
