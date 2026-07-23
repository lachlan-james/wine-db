namespace WineDb.Core.Entities;

/// <summary>Tracks a Message Batches API job. Batch jobs can take up to 24h, so a crashed poller
/// must be able to resume rather than re-spend.</summary>
public class BatchJob
{
    public int Id { get; set; }

    public required string AnthropicBatchId { get; set; }

    public BatchPhase Phase { get; set; }
    public BatchStatus Status { get; set; } = BatchStatus.Created;

    public int RequestCount { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public string? Error { get; set; }
}
