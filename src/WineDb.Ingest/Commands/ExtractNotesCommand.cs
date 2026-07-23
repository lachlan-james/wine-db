using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Core.Extraction;
using WineDb.Core.Parsing;
using WineDb.Ingest.Extraction;

namespace WineDb.Ingest.Commands;

/// <summary>Pass 2 — transcript slice to tasting notes, one request per wine.
///
/// The work set is wines that have a start timestamp <em>and</em> a transcript; the older videos
/// that list wines without timestamps keep their identity and get no notes. Slicing happens here,
/// before anything is sent, so a wine whose segment turns out to be empty costs nothing.</summary>
public static class ExtractNotesCommand
{
    /// <summary>Above this, use the Batch API. Below it, latency matters more than the 50% saving.</summary>
    private const int BatchThreshold = 20;

    private const int BatchPollSeconds = 30;

    /// <summary>Shorter than this and there is nothing to summarise — skip it rather than pay for
    /// a request that can only return nulls.</summary>
    private const int MinSliceChars = 80;

    /// <summary>~3k tokens. Segments average about 77 seconds, but a wine that is the last entry in
    /// a sparse index inherits everything to the end of the video; this caps that blast radius.</summary>
    private const int MaxSliceChars = 12_000;

    /// <summary>Results are applied in a long stream — checkpoint so a crash near the end doesn't
    /// throw away work already paid for.</summary>
    private const int SaveEvery = 100;

    public static async Task<int> RunAsync(
        WineDbContext db, NotesExtractor extractor, PricingSettings pricing, CliOptions opts, CancellationToken ct)
    {
        // A batch left running by an earlier invocation must be resumed, not duplicated — it has
        // already been paid for.
        var resumable = await db.BatchJobs
            .Where(j => j.Phase == BatchPhase.Notes
                        && (j.Status == BatchStatus.Created || j.Status == BatchStatus.InProgress))
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (resumable is not null && !opts.DryRun)
        {
            Log.Information("Resuming batch {BatchId} ({Count} requests) from {CreatedAt:u}",
                resumable.AnthropicBatchId, resumable.RequestCount, resumable.CreatedAt);
            return await AwaitBatchAsync(db, extractor, resumable, ct);
        }

        var (work, skipped) = await BuildWorkSetAsync(db, opts, ct);

        if (skipped > 0)
        {
            Log.Information("Skipped {Skipped} wines whose transcript slice is empty or too short", skipped);
        }

        if (work.Count == 0)
        {
            Log.Information("extract-notes: nothing to do.");
            return 0;
        }

        Log.Information("extract-notes: {Count} wines, model {Model}", work.Count, extractor.Model);

        if (opts.DryRun)
        {
            await EstimateAsync(extractor, pricing, work, ct);
            return 0;
        }

        return work.Count <= BatchThreshold
            ? await RunSynchronousAsync(db, extractor, work, ct)
            : await RunBatchAsync(db, extractor, work, ct);
    }

    /// <summary>Wines with a timestamp and a transcript, paired with their slice. The VTT is parsed
    /// once per video rather than once per wine — six wines share one 200 KB transcript.</summary>
    private static async Task<(List<WorkItem> Work, int Skipped)> BuildWorkSetAsync(
        WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        var query = db.Wines.Where(w => w.StartSeconds != null && w.Video!.TranscriptVtt != null);

        if (opts.VideoId is not null)
        {
            query = query.Where(w => w.VideoId == opts.VideoId);
        }

        if (!opts.Force)
        {
            query = query.Where(w => w.NotesExtractedAt == null);
        }

        var candidates = await query
            .OrderByDescending(w => w.Video!.PublishedAt)
            .ThenBy(w => w.VideoId)
            .ThenBy(w => w.OrdinalInVideo)
            .Select(w => new Candidate(
                w.Id, w.VideoId, w.RawLabel, w.Producer, w.Grape, w.Vintage, w.Region,
                w.StartSeconds!.Value, w.EndSeconds))
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        var work = new List<WorkItem>(candidates.Count);
        var skipped = 0;

        foreach (var group in candidates.GroupBy(c => c.VideoId))
        {
            ct.ThrowIfCancellationRequested();

            var vtt = await db.Videos
                .Where(v => v.Id == group.Key)
                .Select(v => v.TranscriptVtt)
                .FirstOrDefaultAsync(ct);

            var lines = VttParser.Parse(vtt);

            foreach (var candidate in group)
            {
                var end = candidate.EndSeconds ?? candidate.StartSeconds + TimestampIndex.DefaultSegmentSeconds;
                var slice = Truncate(VttParser.Slice(lines, candidate.StartSeconds, end));

                if (slice.Length < MinSliceChars)
                {
                    skipped++;
                    Log.Debug("Wine {WineId} ({Label}) skipped: {Chars} chars between {Start}s and {End}s",
                        candidate.WineId, candidate.RawLabel, slice.Length, candidate.StartSeconds, end);
                    continue;
                }

                work.Add(new WorkItem(
                    candidate.WineId,
                    candidate.RawLabel,
                    new NotesPromptInput(
                        candidate.RawLabel, candidate.Producer, candidate.Grape, candidate.Vintage,
                        candidate.Region, candidate.StartSeconds, end, slice)));
            }
        }

        return (work, skipped);
    }

    private static string Truncate(string slice)
    {
        if (slice.Length <= MaxSliceChars)
        {
            return slice;
        }

        // Cut on a word boundary; a half word at the end of a transcript reads as a caption glitch.
        var cut = slice.LastIndexOf(' ', MaxSliceChars);
        return slice[..(cut > 0 ? cut : MaxSliceChars)];
    }

    /// <summary>Prices the run before spending anything. Input tokens are counted for real via
    /// <c>count_tokens</c> (free) on a sample and extrapolated; output tokens can only be guessed,
    /// so the estimate is labelled as such.</summary>
    private static async Task EstimateAsync(
        NotesExtractor extractor, PricingSettings pricing, List<WorkItem> work, CancellationToken ct)
    {
        // Slice length varies far more than a description does, so sample across the whole work set
        // rather than taking the first N — the newest videos are not representative of the rest.
        var stride = Math.Max(1, work.Count / 10);
        var sample = work.Where((_, i) => i % stride == 0).Take(10).ToList();
        long sampled = 0;

        foreach (var item in sample)
        {
            sampled += await extractor.CountInputTokensAsync(item.Input, ct);
            ct.ThrowIfCancellationRequested();
        }

        var meanInput = (double)sampled / sample.Count;
        var totalInput = meanInput * work.Count;
        var totalOutput = (double)pricing.EstimatedOutputTokensPerNote * work.Count;

        var rate = work.Count > BatchThreshold ? pricing.BatchDiscount : 1.0;
        var inputCost = totalInput / 1_000_000 * pricing.InputPerMillionUsd * rate;
        var outputCost = totalOutput / 1_000_000 * pricing.OutputPerMillionUsd * rate;

        var meanChars = work.Average(w => w.Input.TranscriptSlice.Length);
        var meanSeconds = work.Average(w => w.Input.EndSeconds - w.Input.StartSeconds);

        Log.Information("  segments: {Seconds:F0}s and {Chars:F0} chars on average", meanSeconds, meanChars);
        Log.Information("  sampled {Sample} wines: {Mean:F0} input tokens each (counted, not guessed)",
            sample.Count, meanInput);
        Log.Information("  projected: {Input:N0} input + {Output:N0} output tokens across {Count} wines",
            totalInput, totalOutput, work.Count);
        Log.Information("  route: {Route}", work.Count > BatchThreshold ? "Batch API (50% off)" : "synchronous");
        Log.Information("  ESTIMATED COST: ${Total:F2} (input ${Input:F2} + output ${Output:F2})",
            inputCost + outputCost, inputCost, outputCost);
        Log.Information("Dry run — nothing sent, nothing spent.");
    }

    private static async Task<int> RunSynchronousAsync(
        WineDbContext db, NotesExtractor extractor, List<WorkItem> work, CancellationToken ct)
    {
        var applied = 0;
        var failed = 0;

        for (var i = 0; i < work.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = work[i];

            try
            {
                var result = await extractor.ExtractAsync(item.Input, ct);
                var wine = await db.Wines.FirstAsync(w => w.Id == item.WineId, ct);

                NotesWriter.Apply(wine, result, DateTime.UtcNow);
                await db.SaveChangesAsync(ct);
                applied++;

                Log.Information("[{Index}/{Total}] {Label}: {Notes}",
                    i + 1, work.Count, item.Label, Summarise(result));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // No notes state column: leaving NotesExtractedAt null is what keeps a failed wine
                // in the work set for the next run.
                failed++;
                Log.Warning("[{Index}/{Total}] wine {WineId} ({Label}) failed: {Error}",
                    i + 1, work.Count, item.WineId, item.Label, ex.Message);
            }
        }

        Log.Information("extract-notes done: {Applied} written, {Failed} failed", applied, failed);
        return failed > 0 && applied == 0 ? 1 : 0;
    }

    private static async Task<int> RunBatchAsync(
        WineDbContext db, NotesExtractor extractor, List<WorkItem> work, CancellationToken ct)
    {
        var batchId = await extractor.CreateBatchAsync(
            work.Select(w => (w.WineId, w.Input)).ToList(), ct);

        var job = new BatchJob
        {
            AnthropicBatchId = batchId,
            Phase = BatchPhase.Notes,
            Status = BatchStatus.InProgress,
            RequestCount = work.Count,
            CreatedAt = DateTime.UtcNow
        };

        db.BatchJobs.Add(job);
        await db.SaveChangesAsync(ct);

        Log.Information("Submitted batch {BatchId} with {Count} requests. Safe to Ctrl-C — "
                        + "re-run extract-notes to resume polling.", batchId, work.Count);

        return await AwaitBatchAsync(db, extractor, job, ct);
    }

    private static async Task<int> AwaitBatchAsync(
        WineDbContext db, NotesExtractor extractor, BatchJob job, CancellationToken ct)
    {
        while (true)
        {
            var status = await extractor.GetBatchStatusAsync(job.AnthropicBatchId, ct);

            if (BatchResults.IsTerminal(status))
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
        WineDbContext db, NotesExtractor extractor, string batchId, CancellationToken ct)
    {
        var applied = 0;
        var failed = 0;

        // Results arrive in any order — every one is keyed back to its wine by custom_id.
        await foreach (var entry in extractor.StreamResultsAsync(batchId, ct))
        {
            var wineId = NotesExtractor.WineIdFromCustomId(entry.CustomId);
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
                var result = NotesExtractor.ParseResult(entry.Text!);
                var wine = await db.Wines.FirstOrDefaultAsync(w => w.Id == wineId, ct);

                if (wine is null)
                {
                    // Pass 1 can delete and renumber wines; a result for a row that no longer
                    // exists is stale, not an error worth failing the batch over.
                    Log.Warning("Wine {WineId} no longer exists — result discarded", wineId);
                    continue;
                }

                NotesWriter.Apply(wine, result, DateTime.UtcNow);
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

    private static string Summarise(NotesExtractionResult result)
    {
        var notes = result.TastingNotes is { Length: > 0 } text
            ? text.Length > 80 ? text[..80] + "…" : text
            : "(no notes)";

        return NotesWriter.IsRevealedPrice(result) ? $"{notes} [${result.PriceAud}]" : notes;
    }

    private sealed record Candidate(
        int WineId, string VideoId, string RawLabel, string? Producer, string? Grape, int? Vintage,
        string? Region, int StartSeconds, int? EndSeconds);

    private sealed record WorkItem(int WineId, string Label, NotesPromptInput Input);
}
