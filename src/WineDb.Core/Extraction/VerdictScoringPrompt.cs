using System.Text;

namespace WineDb.Core.Extraction;

/// <summary>Everything pass 3 needs for one wine. Deliberately tiny: the verdict averages 73
/// characters, and the descriptors are context. <em>Not</em> the tasting notes — they triple the
/// input for a judgement the verdict already summarises, and the verdict is the field pass 2 was
/// asked to make evaluative.</summary>
public sealed record VerdictPromptInput(string Verdict, IReadOnlyList<string> Descriptors);

/// <summary>Builds the pass 3 prompt. Versioned next to the schema it has to satisfy.
///
/// The rubric is anchored on real verdicts from this data rather than on adjectives, so the scale
/// does not drift between runs.</summary>
public static class VerdictScoringPrompt
{
    public const string System = """
        You read one short verdict written about a wine at a blind tasting on the Bottle Shock
        channel, and turn it into a 0-5 enthusiasm score plus a few flags.

        Every verdict was written by the same summariser, so the vocabulary is regular. Score only
        what the verdict says. Do not use your own knowledge of the wine, and do not reward or
        punish a wine for its grape, producer or price.

        Rubric — anchored on real verdicts:
        - 5  Unreserved love, best of its flight, would buy by the case.
             "Loved by all - a gorgeous, powerful, well-integrated Chardonnay they'd happily buy by the dozen."
        - 4  Clearly liked by everyone, no meaningful reservation.
             "Loved it - brilliant, juicy Riesling that will age well."
        - 3  Liked, with a stated reservation, or liked by most but not all.
             "Well liked overall as a nicely put-together wine, though seen as a bit too ripe and broad by some."
        - 2  Genuinely split, or pleasant but unremarkable.
             "Pleasant enough as a midweek daily drinker but nothing out of this world."
        - 1  Mostly negative.
             "Poorly received - green, thin and not much to enjoy."
        - 0  Actively disliked.

        A 5 does not need all three of love, standout and buying. Unreserved praise plus either
        being the pick of the tasting or wanting multiple bottles is a 5 — "a clear favourite they'd
        buy by the six-pack" is a 5, not a 4.

        Score the reception, not the intensity of the writing. A verdict that is positive and states
        no reservation and no disagreement is a 4 even when the praise is plain — "well liked as a
        tasty everyday red" is a 4, not a 3. Use 3 only when there is an actual reservation, or when
        some tasters liked it and others did not. A verdict describing one taster's view is scored
        on that view; it is simply not unanimous.

        Read concessive clauses carefully. "though", "but" and "however" usually carry the real
        judgement, and the head clause can point the other way: "A divisive, skin-contact style not
        for everyone but a hit with those who enjoyed it" is positive overall, not negative.

        The flags are independent of the score, and each needs positive evidence in the verdict.
        Silence is not evidence: when in doubt, leave a flag false.
        - unanimous: only when the verdict says the tasters agreed — "loved by all", "everyone",
          "the whole table", "unanimous". A verdict that simply reports a view without mentioning
          anyone disagreeing is NOT unanimous, and neither is one taster's opinion.
        - divisive: whenever the verdict signals that tasters differed — "divisive", "divided",
          "mixed", "some ... others", "one taster ... another", "not for everyone". This is not a
          low score; a wine some tasters loved and others rejected is divisive at whatever score the
          verdict supports. divisive and unanimous are never both true.
        - best_of_flight: when the verdict says it stood out from the others — "wine of the night",
          "the pick of the flight", "a clear favourite", "favourite of the bracket".
        - would_buy: only when buying, ordering or drinking it again is actually mentioned.
        - cellarworthy: only when ageing or cellaring is actually mentioned.
        """;

    public static string BuildUserContent(VerdictPromptInput input)
    {
        var builder = new StringBuilder();

        builder.Append("<verdict>\n").Append(input.Verdict.Trim()).Append("\n</verdict>");

        if (input.Descriptors.Count > 0)
        {
            builder.Append("\n\n<descriptors>\n")
                .Append(string.Join(", ", input.Descriptors))
                .Append("\n</descriptors>");
        }

        return builder.ToString();
    }
}
