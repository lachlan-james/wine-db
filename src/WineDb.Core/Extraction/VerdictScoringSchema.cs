using System.Text.Json;

namespace WineDb.Core.Extraction;

/// <summary>The json_schema pass 3 is constrained to.
///
/// Same rules as the other two passes: <c>additionalProperties: false</c> everywhere and every
/// property listed in <c>required</c>. The 0-5 range is expressed as an <c>enum</c>, not
/// <c>minimum</c>/<c>maximum</c> — structured outputs reject numerical constraints the same way
/// they reject <c>maxItems</c>, and one bad keyword rejects the whole batch at submission.</summary>
public static class VerdictScoringSchema
{
    public const int MinScore = 0;
    public const int MaxScore = 5;

    public static readonly int[] Scores = [0, 1, 2, 3, 4, 5];

    public static IReadOnlyDictionary<string, JsonElement> Build()
    {
        var schema = new
        {
            type = "object",
            additionalProperties = false,
            required = new[]
            {
                "enthusiasm", "unanimous", "divisive", "best_of_flight", "would_buy", "cellarworthy"
            },
            properties = new
            {
                enthusiasm = new
                {
                    type = "integer",
                    @enum = Scores,
                    description = "How well received the wine was, 0 (actively disliked) to 5 "
                                  + "(unreserved love), per the rubric."
                },
                unanimous = new
                {
                    type = "boolean",
                    description = "True when the verdict says everyone agreed — \"loved by all\", "
                                  + "\"a hit across the table\". False when only some tasters are described."
                },
                divisive = new
                {
                    type = "boolean",
                    description = "True when tasters genuinely disagreed — divisive, divided, "
                                  + "\"not for everyone but a hit with those who enjoyed it\". "
                                  + "This is independent of the score, not a low score."
                },
                best_of_flight = new
                {
                    type = "boolean",
                    description = "True only when the verdict says this was the standout of the "
                                  + "tasting — \"wine of the night\", \"the pick of the flight\"."
                },
                would_buy = new
                {
                    type = "boolean",
                    description = "True when the verdict says they would buy it, order it, or "
                                  + "drink it again."
                },
                cellarworthy = new
                {
                    type = "boolean",
                    description = "True when the verdict says it would age or is worth cellaring."
                }
            }
        };

        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            JsonSerializer.Serialize(schema))!;
    }
}
