namespace WineDb.Core.Entities;

/// <summary>One component variety of a wine. A single-variety wine has one row; a GSM has three.
///
/// Exists so the UI can filter on "Grenache" and find the blends too. <see cref="Wine.Grape"/> is
/// still the verbatim string from the description and remains what the list displays — this is the
/// derived, canonical form, rebuilt by <c>normalize-grapes</c> whenever the parser improves.</summary>
public class WineGrape
{
    public int WineId { get; set; }
    public Wine? Wine { get; set; }

    /// <summary>Position within the blend as written, 0-based.</summary>
    public int Ordinal { get; set; }

    /// <summary>Canonical display spelling, e.g. "Mourvèdre".</summary>
    public required string Grape { get; set; }
}
