using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;
using WineDb.Core.Extraction;

namespace WineDb.Ingest.Extraction;

/// <summary>Pass 2: transcript slice -> tasting notes. Same shape as <see cref="WineExtractor"/>,
/// keyed on wine id rather than video id.</summary>
public sealed class NotesExtractor(AnthropicClient client, ExtractionSettings settings)
{
    public string Model => settings.Model;

    public static string CustomId(int wineId) => BatchCustomId.ForNotes(wineId);

    public static int? WineIdFromCustomId(string customId) => BatchCustomId.WineIdFrom(customId);

    public MessageCreateParams BuildRequest(NotesPromptInput input) =>
        new()
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = NotesExtractionPrompt.System,
            OutputConfig = new OutputConfig
            {
                Effort = settings.Effort,
                Format = new JsonOutputFormat { Schema = NotesExtractionSchema.Build() }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = NotesExtractionPrompt.BuildUserContent(input)
                }
            ]
        };

    /// <summary>The Batch API takes its own params type rather than <see cref="MessageCreateParams"/>,
    /// so the same request has to be expressed twice. Keep the two in step.</summary>
    private Params BuildBatchParams(NotesPromptInput input) =>
        new()
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = NotesExtractionPrompt.System,
            OutputConfig = new OutputConfig
            {
                Effort = settings.Effort,
                Format = new JsonOutputFormat { Schema = NotesExtractionSchema.Build() }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = NotesExtractionPrompt.BuildUserContent(input)
                }
            ]
        };

    public async Task<long> CountInputTokensAsync(NotesPromptInput input, CancellationToken ct)
    {
        var request = BuildRequest(input);

        var count = await client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = request.Model,
            System = NotesExtractionPrompt.System,
            Messages = request.Messages
        }, cancellationToken: ct);

        return count.InputTokens;
    }

    /// <summary>Synchronous path — the trial run and new weekly videos.</summary>
    public async Task<NotesExtractionResult> ExtractAsync(NotesPromptInput input, CancellationToken ct)
    {
        var message = await client.Messages.Create(BuildRequest(input), cancellationToken: ct);
        return ParseResult(BatchResults.ExtractText(message.Content.Select(b => b.Value)));
    }

    public async Task<string> CreateBatchAsync(
        IReadOnlyList<(int WineId, NotesPromptInput Input)> work, CancellationToken ct)
    {
        var requests = work
            .Select(w => new Request
            {
                CustomID = CustomId(w.WineId),
                Params = BuildBatchParams(w.Input)
            })
            .ToList();

        var batch = await client.Messages.Batches.Create(
            new BatchCreateParams { Requests = requests }, cancellationToken: ct);

        return batch.ID;
    }

    public async Task<string> GetBatchStatusAsync(string batchId, CancellationToken ct)
    {
        var batch = await client.Messages.Batches.Retrieve(batchId, cancellationToken: ct);
        return BatchResults.NormalizeStatus(batch.ProcessingStatus.ToString());
    }

    public async IAsyncEnumerable<BatchResultEntry> StreamResultsAsync(
        string batchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in client.Messages.Batches.ResultsStreaming(batchId, cancellationToken: ct))
        {
            yield return BatchResults.ToEntry(item);
        }
    }

    public static NotesExtractionResult ParseResult(string json) =>
        JsonSerializer.Deserialize<NotesExtractionResult>(json)
        ?? throw new InvalidOperationException("Model returned no parseable notes result.");
}
