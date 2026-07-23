namespace WineDb.Core.Entities;

/// <summary>A single YouTube video from the channel. Raw description and VTT are stored verbatim
/// so extraction never has to go back to yt-dlp.</summary>
public class Video
{
    /// <summary>YouTube video id, e.g. "7DNwPf5gvtw".</summary>
    public required string Id { get; set; }

    public required string Title { get; set; }

    /// <summary>Raw description, as fetched. Null until fetch-details has run.</summary>
    public string? Description { get; set; }

    /// <summary>SHA-256 of <see cref="Description"/>; drives re-extraction when the channel edits a description.</summary>
    public string? DescriptionHash { get; set; }

    /// <summary>Null for some shorts/live entries in the flat playlist listing.</summary>
    public int? DurationSeconds { get; set; }

    public DateTime? PublishedAt { get; set; }

    /// <summary>Raw auto-caption VTT. Null when the video has no English auto-captions.</summary>
    public string? TranscriptVtt { get; set; }

    // fetch-details bookkeeping. Non-null DetailsFetchedAt means "done, don't refetch";
    // a failure leaves it null so the video stays in the work set.
    public DateTime? DetailsFetchedAt { get; set; }
    public string? DetailsFetchError { get; set; }

    // extract-wines bookkeeping.
    public ExtractionState ExtractionState { get; set; } = ExtractionState.Pending;
    public DateTime? ExtractedAt { get; set; }
    public string? ExtractionModel { get; set; }
    public string? ExtractionError { get; set; }

    /// <summary>Position in the channel listing when the video was first seen, 0 = newest. Set at
    /// insert and not maintained afterwards — it exists so fetch-details can work newest-first
    /// before <see cref="PublishedAt"/> is known.</summary>
    public int ListingPosition { get; set; }

    public DateTime FirstSeenAt { get; set; }
    public DateTime LastSyncedAt { get; set; }

    public List<Wine> Wines { get; set; } = [];
}
