using WineDb.Core.Retail;

namespace WineDb.Core.Entities;

/// <summary>One wine <em>mention in one video</em>, not a canonical wine. The same bottle across
/// three videos is three rows; grouping is done in queries via <see cref="NormalizedKey"/>.</summary>
public class Wine
{
    public int Id { get; set; }

    public required string VideoId { get; set; }
    public Video? Video { get; set; }

    /// <summary>Position in the video's lineup, 1-based.</summary>
    public int OrdinalInVideo { get; set; }

    /// <summary>Verbatim label from the description, e.g. "2024 Prophet's Rock Pinot Gris".</summary>
    public required string RawLabel { get; set; }

    /// <summary>Lowercased producer|vintage|grape, for cross-video grouping.</summary>
    public required string NormalizedKey { get; set; }

    public string? Producer { get; set; }

    /// <summary>Verbatim from the description — may be a blend written any number of ways. The
    /// split, canonical form is <see cref="Grapes"/>; filter on that, display this.</summary>
    public string? Grape { get; set; }

    public List<WineGrape> Grapes { get; set; } = [];

    public string? Region { get; set; }
    public string? Country { get; set; }
    public int? Vintage { get; set; }

    public WineColour Colour { get; set; } = WineColour.Unknown;

    public decimal? PriceAud { get; set; }
    public PriceConfidence PriceConfidence { get; set; } = PriceConfidence.Unknown;

    /// <summary>Transcript slice for this wine. Start comes from the description's timestamp index;
    /// end is derived in C#. Both null on videos with no timestamps.</summary>
    public int? StartSeconds { get; set; }
    public int? EndSeconds { get; set; }

    public string? PurchaseUrl { get; set; }

    public string? TastingNotes { get; set; }

    /// <summary>JSON array of short descriptors.</summary>
    public string? Descriptors { get; set; }

    public string? Verdict { get; set; }
    public DateTime? NotesExtractedAt { get; set; }

    // ---- how well received, scored from Verdict by score-verdicts (M6) ----

    /// <summary>0-5, or null when the wine has never been scored. Null is "we never asked", not
    /// "disliked" — 136 wines have no verdict to score at all, so an enthusiasm sort must exclude
    /// them rather than order them last.</summary>
    public int? Enthusiasm { get; set; }

    /// <summary>Not nullable, unlike <see cref="Enthusiasm"/>: absent flags mean "none of these
    /// applied", which is a real answer. <see cref="ScoredAt"/> is what says whether we asked.</summary>
    public EnthusiasmFlags EnthusiasmFlags { get; set; } = EnthusiasmFlags.None;

    /// <summary>Stamped whenever a response comes back, including a 0 — same trick as
    /// <see cref="NotesExtractedAt"/>, and what stops a re-run paying for the same wine twice.</summary>
    public DateTime? ScoredAt { get; set; }

    // ---- the retailer's current listing, resolved from PurchaseUrl by sync-retail ----
    //
    // Denormalised onto the wine on purpose. The list sorts and filters on the shop price, and the
    // paged query selects ids before fetching rows; putting the price behind a join would drag
    // RetailListing into the sorted query and inflate its memory grant, which is the one thing this
    // schema is careful about. These are all narrow scalars, and sync-retail rewrites them wholesale.

    /// <summary>Handle of the resolved listing, or null when there is nothing to point at.</summary>
    public string? RetailHandle { get; set; }

    public decimal? RetailPriceAud { get; set; }
    public bool? RetailInStock { get; set; }

    /// <summary>Vintage of the listing we priced against. Differs from <see cref="Vintage"/> when the
    /// tasted year has sold through, which the UI has to say out loud — the price is real but it is
    /// not a price for the bottle in the video.</summary>
    public int? RetailVintage { get; set; }

    public RetailMatch RetailMatch { get; set; } = RetailMatch.None;

    /// <summary>When the catalogue this came from was fetched. A stored price with no date is a lie
    /// waiting to happen, so the UI shows it.</summary>
    public DateTime? RetailCheckedAt { get; set; }
}
