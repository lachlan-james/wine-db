using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;
using WineDb.Core.Extraction;

namespace WineDb.Ingest.Extraction;

/// <summary>Pass 1: description -> wines. Wraps the Anthropic client so the command deals in
/// videos and results rather than message params.</summary>
public sealed class WineExtractor(AnthropicClient client, ExtractionSettings settings)
{
    public string Model => settings.Model;

    public static string CustomId(string videoId) => BatchCustomId.ForDescription(videoId);

    public static string? VideoIdFromCustomId(string customId) => BatchCustomId.VideoIdFrom(customId);

    public MessageCreateParams BuildRequest(string videoTitle, string? description)
    {
        var schema = WineExtractionSchema.Build();

        return new MessageCreateParams
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = WineExtractionPrompt.System,
            OutputConfig = new OutputConfig
            {
                Effort = settings.Effort,
                Format = new JsonOutputFormat { Schema = schema }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = WineExtractionPrompt.BuildUserContent(videoTitle, description)
                }
            ]
        };
    }

    /// <summary>The Batch API takes its own params type rather than <see cref="MessageCreateParams"/>,
    /// so the same request has to be expressed twice. Keep the two in step.</summary>
    private Params BuildBatchParams(string videoTitle, string? description) =>
        new()
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = WineExtractionPrompt.System,
            OutputConfig = new OutputConfig
            {
                Effort = settings.Effort,
                Format = new JsonOutputFormat { Schema = WineExtractionSchema.Build() }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = WineExtractionPrompt.BuildUserContent(videoTitle, description)
                }
            ]
        };

    public async Task<long> CountInputTokensAsync(
        string videoTitle, string? description, CancellationToken ct)
    {
        var request = BuildRequest(videoTitle, description);

        var count = await client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = request.Model,
            System = WineExtractionPrompt.System,
            Messages = request.Messages
        }, cancellationToken: ct);

        return count.InputTokens;
    }

    /// <summary>Synchronous path — used for the trial run and for new weekly videos, where waiting
    /// up to 24h on a batch for one video would be silly.</summary>
    public async Task<WineExtractionResult> ExtractAsync(
        string videoTitle, string? description, CancellationToken ct)
    {
        var message = await client.Messages.Create(BuildRequest(videoTitle, description), cancellationToken: ct);
        return ParseResult(ExtractText(message.Content.Select(b => b.Value)));
    }

    public async Task<string> CreateBatchAsync(
        IReadOnlyList<(string VideoId, string Title, string? Description)> work, CancellationToken ct)
    {
        var requests = work
            .Select(w => new Request
            {
                CustomID = CustomId(w.VideoId),
                Params = BuildBatchParams(w.Title, w.Description)
            })
            .ToList();

        var batch = await client.Messages.Batches.Create(
            new BatchCreateParams { Requests = requests }, cancellationToken: ct);

        return batch.ID;
    }

    public async Task<string> GetBatchStatusAsync(string batchId, CancellationToken ct)
    {
        var batch = await client.Messages.Batches.Retrieve(batchId, cancellationToken: ct);
        return NormalizeStatus(batch.ProcessingStatus.ToString());
    }

    /// <summary>ProcessingStatus stringifies to its raw JSON form — quotes included — so a naive
    /// comparison against "ended" never matches and the poller spins forever. Strip them.</summary>
    public static string NormalizeStatus(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "unknown" : raw.Trim().Trim('"').ToLowerInvariant();

    public async IAsyncEnumerable<BatchResultEntry> StreamResultsAsync(
        string batchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in client.Messages.Batches.ResultsStreaming(batchId, cancellationToken: ct))
        {
            yield return ToEntry(item);
        }
    }

    public static WineExtractionResult ParseResult(string json) =>
        JsonSerializer.Deserialize<WineExtractionResult>(json)
        ?? throw new InvalidOperationException("Model returned no parseable extraction result.");

    private static BatchResultEntry ToEntry(MessageBatchIndividualResponse item)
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

    private static string DescribeFailure(object? result) => result switch
    {
        MessageBatchErroredResult errored => $"errored: {errored.Error}",
        MessageBatchCanceledResult => "canceled",
        MessageBatchExpiredResult => "expired (resubmit)",
        _ => "unknown batch result type"
    };

    public static string ExtractText(IEnumerable<object?> blocks)
    {
        var text = string.Concat(blocks.OfType<TextBlock>().Select(b => b.Text));

        return text.Length > 0
            ? text
            : throw new InvalidOperationException("Model response contained no text block.");
    }
}

/// <summary>One batch result, flattened to the two outcomes the caller cares about.</summary>
public sealed record BatchResultEntry(string CustomId, string? Text, string? Error);

public sealed record ExtractionSettings(string Model, int MaxTokens, Effort Effort)
{
    public static ExtractionSettings FromConfiguration(string? model, string? effort, int? maxTokens) =>
        new(
            model ?? "claude-opus-4-8",
            maxTokens ?? 8000,
            Enum.TryParse<Effort>(effort, ignoreCase: true, out var parsed) ? parsed : Effort.Low);
}
