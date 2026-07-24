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
}
