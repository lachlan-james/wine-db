using System.Globalization;
using System.Text;

namespace WineDb.Core.Extraction;

/// <summary>Everything pass 2 needs to prompt for one wine. The slice is already cut and cleaned by
/// <see cref="Parsing.VttParser"/> — the model never sees raw VTT.</summary>
public sealed record NotesPromptInput(
    string Label,
    string? Producer,
    string? Grape,
    int? Vintage,
    string? Region,
    int StartSeconds,
    int EndSeconds,
    string TranscriptSlice);

/// <summary>Builds the pass 2 prompt. Versioned next to the schema it has to satisfy.</summary>
public static class NotesExtractionPrompt
{
    /// <summary>Stable across every request in a batch, so it sits in the system block.</summary>
    public const string System = """
        You read one slice of an auto-generated transcript from the Bottle Shock wine channel — the
        stretch of a blind tasting where a single wine is poured and discussed — and summarise what
        the tasters said about it.

        The wine's identity is given to you and is correct: it comes from the video description, not
        the transcript. Auto-captions mangle wine vocabulary badly ("rezlingesque gvertzy" is
        Riesling-esque Gewurztraminer, "sulurous" is sulfurous). Read through that noise. Never
        re-identify the wine from the transcript and never contradict the identity you were given.

        Rules:
        - tasting_notes: one to three sentences of plain prose covering aroma, palate and structure,
          in the tasters' terms. No speaker names, no commentary on the show's format, no filler.
          Null if the slice does not actually discuss the wine.
        - descriptors: short lowercase terms that were said or clearly meant. Concrete sensory or
          structural words only — "citrus", "brambly fruit", "high acid", "oaky", "grippy tannin".
          Not "nice" or "interesting". Empty when nothing concrete was said.
        - verdict: one short sentence on how the wine was received overall, when there is a clear
          view. Null otherwise.
        - PRICE — read this twice. These are blind tastings and guessing the price is part of the
          format, so most numbers you hear ("I reckon $38", "28 bucks", "somewhere in the twenties")
          are guesses and are worthless. Set price_basis "revealed" and fill price_aud only when the
          real price is disclosed, which sounds like "this is a $45 wine", "it retails for $45",
          "comes in at $45", usually after the reveal. If the only numbers are guesses, set "guess".
          If no price comes up, set "none". When you cannot tell the difference, choose "guess" — a
          wrong price is much worse than no price.
        - Report only what was said in this slice. Do not add your own knowledge of the wine.
        """;

    public static string BuildUserContent(NotesPromptInput input)
    {
        var builder = new StringBuilder();

        // Identity first: it is the reliable half of the prompt, and it stops the model
        // "correcting" the wine into whatever the captions garbled it into.
        builder.Append("<wine>\n");
        builder.Append("label: ").Append(input.Label).Append('\n');
        AppendIfPresent(builder, "producer", input.Producer);
        AppendIfPresent(builder, "grape", input.Grape);
        AppendIfPresent(builder, "vintage", input.Vintage?.ToString(CultureInfo.InvariantCulture));
        AppendIfPresent(builder, "region", input.Region);
        builder.Append("</wine>\n\n");

        builder.Append("<transcript_slice from_seconds=\"").Append(input.StartSeconds)
            .Append("\" to_seconds=\"").Append(input.EndSeconds).Append("\">\n");
        builder.Append(input.TranscriptSlice).Append("\n</transcript_slice>");

        return builder.ToString();
    }

    private static void AppendIfPresent(StringBuilder builder, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            builder.Append(name).Append(": ").Append(value.Trim()).Append('\n');
        }
    }
}
