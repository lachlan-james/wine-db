using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Core.Extraction;
using WineDb.Ingest.Extraction;

namespace WineDb.Ingest.Commands;

/// <summary>Pass 1 — the first command that spends money.
///
/// Small work sets go through the synchronous API (the trial run, and new weekly videos, where a
/// 24h batch wait for one video would be absurd). Anything larger goes through the Batch API at
/// half price. Either way <c>--dry-run</c> prints the work set and a cost estimate and exits
/// without sending a billable request.</summary>
public static class ExtractWinesCommand
{
    /// <summary>Above this, use the Batch API. Below it, latency matters more than the 50% saving.</summary>
    private const int BatchThreshold = 20;

    private const int BatchPollSeconds = 30;

    public static async Task<int> RunAsync(
        WineDbContext db, WineExtractor extractor, PricingSettings pricing, CliOptions opts, CancellationToken ct)
    {
        // A batch left running by an earlier invocation must be resumed, not duplicated — it has
        // already been paid for.
        var resumable = await db.BatchJobs
            .Where(j => j.Phase == BatchPhase.Descriptions
                        && (j.Status == BatchStatus.Created || j.Status == BatchStatus.InProgress))
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (resumable is not null && !opts.DryRun)
        {
            Log.Information("Resuming batch {BatchId} ({Count} requests) from {CreatedAt:u}",
                resumable.AnthropicBatchId, resumable.RequestCount, resumable.CreatedAt);
            return await AwaitBatchAsync(db, extractor, resumable, ct);
        }

        var query = db.Videos.Where(v => v.Description != null);

        if (opts.VideoId is not null)
        {
            query = query.Where(v => v.Id == opts.VideoId);
        }

        if (!opts.Force)
        {
            // Extracted and NoWines are both terminal — a video classified as having no lineup
            // costs one call and is never revisited.
            query = query.Where(v => v.ExtractionState == ExtractionState.Pending
                                     || v.ExtractionState == ExtractionState.Failed);
        }

        var work = await query
            .OrderByDescending(v => v.FirstSeenAt)
            .ThenBy(v => v.ListingPosition)
            .Select(v => new WorkItem(v.Id, v.Title, v.Description))
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        if (work.Count == 0)
        {
            Log.Information("extract-wines: nothing to do.");
            return 0;
        }

        Log.Information("extract-wines: {Count} videos, model {Model}", work.Count, extractor.Model);

        if (opts.DryRun)
        {
            await EstimateAsync(extractor, pricing, work, ct);
            return 0;
        }

        return work.Count <= BatchThreshold
            ? await RunSynchronousAsync(db, extractor, work, ct)
            : await RunBatchAsync(db, extractor, work, ct);
    }

    /// <summary>Prices the run before spending anything. Input tokens are counted for real via
    /// <c>count_tokens</c> (free) on a sample and extrapolated; output tokens can only be guessed,
    /// so the estimate is labelled as such.</summary>
    private static async Task EstimateAsync(
        WineExtractor extractor, PricingSettings pricing, List<WorkItem> work, CancellationToken ct)
    {
        var sample = work.Take(Math.Min(10, work.Count)).ToList();
        long sampled = 0;

        foreach (var item in sample)
        {
            sampled += await extractor.CountInputTokensAsync(item.Title, item.Description, ct);
            ct.ThrowIfCancellationRequested();
        }

        var meanInput = (double)sampled / sample.Count;
        var totalInput = meanInput * work.Count;
        var totalOutput = (double)pricing.EstimatedOutputTokensPerVideo * work.Count;

        var rate = work.Count > BatchThreshold ? pricing.BatchDiscount : 1.0;
        var inputCost = totalInput / 1_000_000 * pricing.InputPerMillionUsd * rate;
        var outputCost = totalOutput / 1_000_000 * pricing.OutputPerMillionUsd * rate;

        Log.Information("  sampled {Sample} videos: {Mean:F0} input tokens each (counted, not guessed)",
            sample.Count, meanInput);
        Log.Information("  projected: {Input:N0} input + {Output:N0} output tokens across {Count} videos",
            totalInput, totalOutput, work.Count);
        Log.Information("  route: {Route}", work.Count > BatchThreshold ? "Batch API (50% off)" : "synchronous");
        Log.Information("  ESTIMATED COST: ${Total:F2} (input ${Input:F2} + output ${Output:F2})",
            inputCost + outputCost, inputCost, outputCost);
        Log.Information("Dry run — nothing sent, nothing spent.");
    }

    private static async Task<int> RunSynchronousAsync(
        WineDbContext db, WineExtractor extractor, List<WorkItem> work, CancellationToken ct)
    {
        var succeeded = 0;
        var noWines = 0;
        var failed = 0;

        for (var i = 0; i < work.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = work[i];

            try
            {
                var result = await extractor.ExtractAsync(item.Title, item.Description, ct);
                var video = await db.Videos.FirstAsync(v => v.Id == item.Id, ct);

                await ExtractionWriter.ApplyAsync(db, video, result, extractor.Model, ct);

                if (result.HasWineLineup && result.Wines.Count > 0)
                {
                    succeeded++;
                    Log.Information("[{Index}/{Total}] {VideoId} {Count} wines: {Labels}",
                        i + 1, work.Count, item.Id, result.Wines.Count,
                        string.Join(", ", result.Wines.Select(w => w.RawLabel)));
                }
                else
                {
                    noWines++;
                    Log.Information("[{Index}/{Total}] {VideoId} no wine lineup", i + 1, work.Count, item.Id);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning("[{Index}/{Total}] {VideoId} failed: {Error}", i + 1, work.Count, item.Id, ex.Message);
                await ExtractionWriter.MarkFailedAsync(db, item.Id, ex.Message, ct);
            }
        }

        Log.Information("extract-wines done: {Wines} with wines, {NoWines} without, {Failed} failed",
            succeeded, noWines, failed);
        return failed > 0 && succeeded == 0 ? 1 : 0;
    }

    private static async Task<int> RunBatchAsync(
        WineDbContext db, WineExtractor extractor, List<WorkItem> work, CancellationToken ct)
    {
        var batchId = await extractor.CreateBatchAsync(
            work.Select(w => (w.Id, w.Title, w.Description)).ToList(), ct);

        var job = new BatchJob
        {
            AnthropicBatchId = batchId,
            Phase = BatchPhase.Descriptions,
            Status = BatchStatus.InProgress,
            RequestCount = work.Count,
            CreatedAt = DateTime.UtcNow
        };

        db.BatchJobs.Add(job);
        await db.SaveChangesAsync(ct);

        Log.Information("Submitted batch {BatchId} with {Count} requests. Safe to Ctrl-C — "
                        + "re-run extract-wines to resume polling.", batchId, work.Count);

        return await AwaitBatchAsync(db, extractor, job, ct);
    }

    private static async Task<int> AwaitBatchAsync(
        WineDbContext db, WineExtractor extractor, BatchJob job, CancellationToken ct)
    {
        while (true)
        {
            var status = await extractor.GetBatchStatusAsync(job.AnthropicBatchId, ct);

            if (status is "ended" or "canceled" or "expired")
            {
                break;
            }

            Log.Information("Batch {BatchId}: {Status} — polling again in {Seconds}s",
                job.AnthropicBatchId, status, BatchPollSeconds);
            await Task.Delay(TimeSpan.FromSeconds(BatchPollSeconds), ct);
        }

        Log.Information("Batch {BatchId} ended — applying results", job.AnthropicBatchId);
        var (applied, failed) = await ApplyBatchResultsAsync(db, extractor, job.AnthropicBatchId, ct);

        job.Status = failed > 0 && applied == 0 ? BatchStatus.Failed : BatchStatus.Completed;
        job.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        Log.Information("Batch complete: {Applied} applied, {Failed} failed", applied, failed);
        return failed > 0 && applied == 0 ? 1 : 0;
    }

    private static async Task<(int Applied, int Failed)> ApplyBatchResultsAsync(
        WineDbContext db, WineExtractor extractor, string batchId, CancellationToken ct)
    {
        var applied = 0;
        var failed = 0;

        // Results arrive in any order — every one is keyed back to its video by custom_id.
        await foreach (var entry in extractor.StreamResultsAsync(batchId, ct))
        {
            var videoId = WineExtractor.VideoIdFromCustomId(entry.CustomId);
            if (videoId is null)
            {
                Log.Warning("Skipping result with unrecognised custom_id {CustomId}", entry.CustomId);
                continue;
            }

            if (entry.Error is not null)
            {
                failed++;
                Log.Warning("{VideoId} errored in batch: {Error}", videoId, entry.Error);
                await ExtractionWriter.MarkFailedAsync(db, videoId, entry.Error, ct);
                continue;
            }

            try
            {
                var result = WineExtractor.ParseResult(entry.Text!);
                var video = await db.Videos.FirstAsync(v => v.Id == videoId, ct);
                await ExtractionWriter.ApplyAsync(db, video, result, extractor.Model, ct);
                applied++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning("{VideoId} result could not be applied: {Error}", videoId, ex.Message);
                await ExtractionWriter.MarkFailedAsync(db, videoId, ex.Message, ct);
            }
        }

        return (applied, failed);
    }

    private sealed record WorkItem(string Id, string Title, string? Description);
}

public sealed record PricingSettings(
    double InputPerMillionUsd,
    double OutputPerMillionUsd,
    double BatchDiscount,
    int EstimatedOutputTokensPerVideo,
    int EstimatedOutputTokensPerNote);
