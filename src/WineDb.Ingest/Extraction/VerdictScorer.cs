using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;
using WineDb.Core.Extraction;

namespace WineDb.Ingest.Extraction;

/// <summary>Pass 3: verdict -> enthusiasm score. Same shape as the other two extractors, with two
/// deliberate differences.
///
/// It runs on Haiku 4.5 rather than <c>claude-opus-4-8</c>: this is a short classification against
/// a fixed rubric, which is what Haiku is for, and opus buys nothing here. And it sends no
/// <c>effort</c> — that parameter is not supported on Haiku 4.5 and is rejected, which on the batch
/// path would take out all 1,253 requests at submission.</summary>
public sealed class VerdictScorer(AnthropicClient client, ScoringSettings settings)
{
    public string Model => settings.Model;

    public static string CustomId(int wineId) => BatchCustomId.ForVerdict(wineId);

    public static int? WineIdFromCustomId(string customId) => BatchCustomId.WineIdFromVerdict(customId);

    public MessageCreateParams BuildRequest(VerdictPromptInput input) =>
        new()
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = VerdictScoringPrompt.System,
            OutputConfig = new OutputConfig
            {
                Format = new JsonOutputFormat { Schema = VerdictScoringSchema.Build() }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = VerdictScoringPrompt.BuildUserContent(input)
                }
            ]
        };

    /// <summary>The Batch API takes its own params type, so the same request is expressed twice.
    /// Keep the two in step.</summary>
    private Params BuildBatchParams(VerdictPromptInput input) =>
        new()
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = VerdictScoringPrompt.System,
            OutputConfig = new OutputConfig
            {
                Format = new JsonOutputFormat { Schema = VerdictScoringSchema.Build() }
            },
            Messages =
            [
                new MessageParam
                {
                    Role = Role.User,
                    Content = VerdictScoringPrompt.BuildUserContent(input)
                }
            ]
        };

    public async Task<long> CountInputTokensAsync(VerdictPromptInput input, CancellationToken ct)
    {
        var request = BuildRequest(input);

        var count = await client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = request.Model,
            System = VerdictScoringPrompt.System,
            Messages = request.Messages
        }, cancellationToken: ct);

        return count.InputTokens;
    }

    /// <summary>Synchronous path — the trial run, and re-scoring one video's wines.</summary>
    public async Task<VerdictScoringResult> ScoreAsync(VerdictPromptInput input, CancellationToken ct)
    {
        var message = await client.Messages.Create(BuildRequest(input), cancellationToken: ct);
        return ParseResult(BatchResults.ExtractText(message.Content.Select(b => b.Value)));
    }

    public async Task<string> CreateBatchAsync(
        IReadOnlyList<(int WineId, VerdictPromptInput Input)> work, CancellationToken ct)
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

    public static VerdictScoringResult ParseResult(string json) =>
        JsonSerializer.Deserialize<VerdictScoringResult>(json)
        ?? throw new InvalidOperationException("Model returned no parseable scoring result.");
}

/// <summary>Pass 3 model settings. Separate from <see cref="ExtractionSettings"/> because it
/// carries no effort level — Haiku 4.5 rejects the parameter — and because the two passes that
/// have already been paid for should not move when this one is tuned.</summary>
public sealed record ScoringSettings(string Model, int MaxTokens)
{
    public static ScoringSettings FromConfiguration(string? model, int? maxTokens) =>
        new(model ?? "claude-haiku-4-5", maxTokens ?? 200);
}

/// <summary>Haiku 4.5 list rates, for the dry-run estimate only. Never charged from here.</summary>
public sealed record ScoringPricing(
    double InputPerMillionUsd,
    double OutputPerMillionUsd,
    double BatchDiscount,
    int EstimatedOutputTokensPerVerdict);
