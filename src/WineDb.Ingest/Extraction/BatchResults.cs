using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;

namespace WineDb.Ingest.Extraction;

/// <summary>One batch result, flattened to the two outcomes the caller cares about.</summary>
public sealed record BatchResultEntry(string CustomId, string? Text, string? Error);

/// <summary>The parts of batch handling that are identical for both passes: reading a result entry,
/// pulling the text out of a message, and the status-string quirk. Shared so pass 2 cannot drift
/// from the pass 1 behaviour that was learned the expensive way.</summary>
public static class BatchResults
{
    public static BatchResultEntry ToEntry(MessageBatchIndividualResponse item)
    {
        var customId = item.CustomID;

        if (item.Result.Value is MessageBatchSucceededResult succeeded)
        {
            try
            {
                return new BatchResultEntry(
                    customId, ExtractText(succeeded.Message.Content.Select(b => b.Value)), null);
            }
            catch (Exception ex)
            {
                return new BatchResultEntry(customId, null, ex.Message);
            }
        }

        return new BatchResultEntry(customId, null, DescribeFailure(item.Result.Value));
    }

    public static string ExtractText(IEnumerable<object?> blocks)
    {
        var text = string.Concat(blocks.OfType<TextBlock>().Select(b => b.Text));

        return text.Length > 0
            ? text
            : throw new InvalidOperationException("Model response contained no text block.");
    }

    /// <summary>ProcessingStatus stringifies to its raw JSON form — quotes included — so a naive
    /// comparison against "ended" never matches and the poller spins forever. Strip them.</summary>
    public static string NormalizeStatus(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "unknown" : raw.Trim().Trim('"').ToLowerInvariant();

    /// <summary>A batch that has stopped producing work, however it stopped.</summary>
    public static bool IsTerminal(string status) => status is "ended" or "canceled" or "expired";

    private static string DescribeFailure(object? result) => result switch
    {
        MessageBatchErroredResult errored => $"errored: {errored.Error}",
        MessageBatchCanceledResult => "canceled",
        MessageBatchExpiredResult => "expired (resubmit)",
        _ => "unknown batch result type"
    };
}
