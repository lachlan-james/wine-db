using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Core.Extraction;
using WineDb.Ingest.Extraction;

namespace WineDb.Ingest.Commands;

/// <summary>Pass 3 — verdict to a sortable enthusiasm score, one request per wine.
///
/// The work set is wines that carry a verdict; a wine with no verdict is never scored and stays
/// null forever, because "we never asked" is not the same as "disliked".</summary>
public static class ScoreVerdictsCommand
{
    /// <summary>Above this, use the Batch API. Below it, latency matters more than the 50% saving.</summary>
    private const int BatchThreshold = 20;

    private const int BatchPollSeconds = 30;

    /// <summary>Results are applied in a long stream — checkpoint so a crash near the end doesn't
    /// throw away work already paid for.</summary>
    private const int SaveEvery = 200;

    public static async Task<int> RunAsync(
        WineDbContext db, VerdictScorer scorer, ScoringPricing pricing, CliOptions opts, CancellationToken ct)
    {
        // A batch left running by an earlier invocation must be resumed, not duplicated — it has
        // already been paid for.
        var resumable = await db.BatchJobs
            .Where(j => j.Phase == BatchPhase.Verdicts
                        && (j.Status == BatchStatus.Created || j.Status == BatchStatus.InProgress))
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (resumable is not null && !opts.DryRun)
        {
            Log.Information("Resuming batch {BatchId} ({Count} requests) from {CreatedAt:u}",
                resumable.AnthropicBatchId, resumable.RequestCount, resumable.CreatedAt);
            return await AwaitBatchAsync(db, scorer, resumable, ct);
        }

        var work = await BuildWorkSetAsync(db, opts, ct);

        if (work.Count == 0)
        {
            Log.Information("score-verdicts: nothing to do.");
            return 0;
        }

        Log.Information("score-verdicts: {Count} wines, model {Model}", work.Count, scorer.Model);

        if (opts.DryRun)
        {
            await EstimateAsync(scorer, pricing, work, ct);
            return 0;
        }

        return work.Count <= BatchThreshold
            ? await RunSynchronousAsync(db, scorer, work, ct)
            : await RunBatchAsync(db, scorer, work, ct);
    }

    private static async Task<List<WorkItem>> BuildWorkSetAsync(
        WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        var query = db.Wines.Where(w => w.Verdict != null);

        if (opts.VideoId is not null)
        {
            query = query.Where(w => w.VideoId == opts.VideoId);
        }

        if (!opts.Force)
        {
            query = query.Where(w => w.ScoredAt == null);
        }

        var rows = await query
            .OrderBy(w => w.Id)
            .Select(w => new { w.Id, w.RawLabel, w.Verdict, w.Descriptors })
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        return rows
            .Select(r => new WorkItem(
                r.Id,
                r.RawLabel,
                new VerdictPromptInput(r.Verdict!, VerdictScoreWriter.ParseDescriptors(r.Descriptors))))
            .ToList();
    }

    /// <summary>Prices the run before spending anything. Input tokens are counted for real via
    /// <c>count_tokens</c> (free) on a sample and extrapolated; output tokens can only be guessed.
    /// A verdict averages 73 characters, so a sample of ten is representative here in a way it is
    /// not for a transcript slice.</summary>
    private static async Task EstimateAsync(
        VerdictScorer scorer, ScoringPricing pricing, List<WorkItem> work, CancellationToken ct)
    {
        var stride = Math.Max(1, work.Count / 10);
        var sample = work.Where((_, i) => i % stride == 0).Take(10).ToList();
        long sampled = 0;

        foreach (var item in sample)
        {
            sampled += await scorer.CountInputTokensAsync(item.Input, ct);
            ct.ThrowIfCancellationRequested();
        }

        var meanInput = (double)sampled / sample.Count;
        var totalInput = meanInput * work.Count;
        var totalOutput = (double)pricing.EstimatedOutputTokensPerVerdict * work.Count;

        var rate = work.Count > BatchThreshold ? pricing.BatchDiscount : 1.0;
        var inputCost = totalInput / 1_000_000 * pricing.InputPerMillionUsd * rate;
        var outputCost = totalOutput / 1_000_000 * pricing.OutputPerMillionUsd * rate;

        Log.Information("  sampled {Sample} wines: {Mean:F0} input tokens each (counted, not guessed)",
            sample.Count, meanInput);
        Log.Information("  projected: {Input:N0} input + {Output:N0} output tokens across {Count} wines",
            totalInput, totalOutput, work.Count);
        Log.Information("  route: {Route}", work.Count > BatchThreshold ? "Batch API (50% off)" : "synchronous");
        Log.Information("  ESTIMATED COST: ${Total:F2} (input ${Input:F2} + output ${Output:F2})",
            inputCost + outputCost, inputCost, outputCost);
        Log.Information("Dry run — nothing sent, nothing spent. --dry-run does not validate the "
                        + "output schema: trial with --limit 20 and read all 20 against the rubric first.");
    }

    private static async Task<int> RunSynchronousAsync(
        WineDbContext db, VerdictScorer scorer, List<WorkItem> work, CancellationToken ct)
    {
        var applied = 0;
        var failed = 0;

        for (var i = 0; i < work.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = work[i];

            try
            {
                var result = await scorer.ScoreAsync(item.Input, ct);
                var wine = await db.Wines.FirstAsync(w => w.Id == item.WineId, ct);

                VerdictScoreWriter.Apply(wine, result, DateTime.UtcNow);
                await db.SaveChangesAsync(ct);
                applied++;

                Log.Information("[{Index}/{Total}] {Label}: {Score}/5 {Flags}\n    {Verdict}",
                    i + 1, work.Count, item.Label, wine.Enthusiasm,
                    wine.EnthusiasmFlags == EnthusiasmFlags.None ? "" : $"[{wine.EnthusiasmFlags}]",
                    item.Input.Verdict);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // No error column: leaving ScoredAt null is what keeps a failed wine in the work set.
                failed++;
                Log.Warning("[{Index}/{Total}] wine {WineId} ({Label}) failed: {Error}",
                    i + 1, work.Count, item.WineId, item.Label, ex.Message);
            }
        }

        Log.Information("score-verdicts done: {Applied} scored, {Failed} failed", applied, failed);
        return failed > 0 && applied == 0 ? 1 : 0;
    }

    private static async Task<int> RunBatchAsync(
        WineDbContext db, VerdictScorer scorer, List<WorkItem> work, CancellationToken ct)
    {
        var batchId = await scorer.CreateBatchAsync(
            work.Select(w => (w.WineId, w.Input)).ToList(), ct);

        var job = new BatchJob
        {
            AnthropicBatchId = batchId,
            Phase = BatchPhase.Verdicts,
            Status = BatchStatus.InProgress,
            RequestCount = work.Count,
            CreatedAt = DateTime.UtcNow
        };

        db.BatchJobs.Add(job);
        await db.SaveChangesAsync(ct);

        Log.Information("Submitted batch {BatchId} with {Count} requests. Safe to Ctrl-C — "
                        + "re-run score-verdicts to resume polling.", batchId, work.Count);

        return await AwaitBatchAsync(db, scorer, job, ct);
    }

    private static async Task<int> AwaitBatchAsync(
        WineDbContext db, VerdictScorer scorer, BatchJob job, CancellationToken ct)
    {
        while (true)
        {
            var status = await scorer.GetBatchStatusAsync(job.AnthropicBatchId, ct);

            if (BatchResults.IsTerminal(status))
            {
                break;
            }

            Log.Information("Batch {BatchId}: {Status} — polling again in {Seconds}s",
                job.AnthropicBatchId, status, BatchPollSeconds);
            await Task.Delay(TimeSpan.FromSeconds(BatchPollSeconds), ct);
        }

        Log.Information("Batch {BatchId} ended — applying results", job.AnthropicBatchId);
        var (applied, failed) = await ApplyBatchResultsAsync(db, scorer, job.AnthropicBatchId, ct);

        job.Status = failed > 0 && applied == 0 ? BatchStatus.Failed : BatchStatus.Completed;
        job.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        Log.Information("Batch complete: {Applied} applied, {Failed} failed", applied, failed);
        return failed > 0 && applied == 0 ? 1 : 0;
    }

    private static async Task<(int Applied, int Failed)> ApplyBatchResultsAsync(
        WineDbContext db, VerdictScorer scorer, string batchId, CancellationToken ct)
    {
        var applied = 0;
        var failed = 0;

        // Results arrive in any order — every one is keyed back to its wine by custom_id.
        await foreach (var entry in scorer.StreamResultsAsync(batchId, ct))
        {
            var wineId = VerdictScorer.WineIdFromCustomId(entry.CustomId);
            if (wineId is null)
            {
                Log.Warning("Skipping result with unrecognised custom_id {CustomId}", entry.CustomId);
                continue;
            }

            if (entry.Error is not null)
            {
                failed++;
                Log.Warning("Wine {WineId} errored in batch: {Error}", wineId, entry.Error);
                continue;
            }

            try
            {
                var result = VerdictScorer.ParseResult(entry.Text!);
                var wine = await db.Wines.FirstOrDefaultAsync(w => w.Id == wineId, ct);

                if (wine is null)
                {
                    Log.Warning("Wine {WineId} no longer exists — result discarded", wineId);
                    continue;
                }

                VerdictScoreWriter.Apply(wine, result, DateTime.UtcNow);
                applied++;

                if (applied % SaveEvery == 0)
                {
                    await db.SaveChangesAsync(ct);
                    Log.Information("Applied {Applied} results so far", applied);
                }
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning("Wine {WineId} result could not be applied: {Error}", wineId, ex.Message);
            }
        }

        await db.SaveChangesAsync(ct);
        return (applied, failed);
    }

    private sealed record WorkItem(int WineId, string Label, VerdictPromptInput Input);
}
