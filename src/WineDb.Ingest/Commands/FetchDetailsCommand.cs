using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;

namespace WineDb.Ingest.Commands;

/// <summary>Fetches the description and English auto-caption VTT for each video and stores both raw.
/// One yt-dlp invocation per video, sequential with a delay. Free, ~15 min for the full backfill.
///
/// Resumable by construction: <see cref="Video.DetailsFetchedAt"/> is only set on success, so an
/// interrupted or failed run leaves the video in the work set.</summary>
public static class FetchDetailsCommand
{
    private const int RateLimitBackoffMs = 120_000;

    public static async Task<int> RunAsync(
        WineDbContext db, YtDlpRunner ytDlp, int delayMs, CliOptions opts, CancellationToken ct)
    {
        var query = db.Videos.AsQueryable();

        if (opts.VideoId is not null)
        {
            query = query.Where(v => v.Id == opts.VideoId);
        }

        if (!opts.Force)
        {
            query = query.Where(v => v.DetailsFetchedAt == null);
        }

        // Newest first, so an interrupted run has still covered the recent catalogue. PublishedAt is
        // null until this command has run, hence ordering on when/where the video was first listed.
        var work = await query
            .OrderByDescending(v => v.FirstSeenAt)
            .ThenBy(v => v.ListingPosition)
            .Select(v => new WorkItem(v.Id, v.Title, v.DescriptionHash, v.ExtractionState))
            .Take(opts.Limit ?? int.MaxValue)
            .ToListAsync(ct);

        var previouslyFailed = await db.Videos.CountAsync(v => v.DetailsFetchError != null, ct);

        Log.Information(
            "fetch-details: {Count} videos to fetch ({Failed} of them previously failed), ~{Minutes:F0} min at {DelayMs}ms apart",
            work.Count, previouslyFailed, work.Count * (delayMs + 2500) / 60000.0, delayMs);

        if (opts.DryRun)
        {
            foreach (var item in work.Take(20))
            {
                Log.Information("  would fetch {VideoId} {Title}", item.Id, Truncate(item.Title, 80));
            }

            Log.Information("Dry run — nothing fetched.");
            return 0;
        }

        if (work.Count == 0)
        {
            return 0;
        }

        var scratch = Directory.CreateTempSubdirectory("winedb-vtt-");
        var succeeded = 0;
        var failed = 0;
        var noCaptions = 0;

        try
        {
            for (var i = 0; i < work.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = work[i];

                try
                {
                    var fetched = await FetchOneAsync(ytDlp, item.Id, scratch.FullName, ct);

                    if (fetched.Vtt is null)
                    {
                        noCaptions++;
                    }

                    await StoreAsync(db, item, fetched, ct);
                    succeeded++;

                    Log.Information(
                        "[{Index}/{Total}] {VideoId} description {DescChars} chars, transcript {VttChars} chars",
                        i + 1, work.Count, item.Id, fetched.Description?.Length ?? 0, fetched.Vtt?.Length ?? 0);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed++;
                    Log.Warning("[{Index}/{Total}] {VideoId} failed: {Error}", i + 1, work.Count, item.Id, ex.Message);

                    await db.Videos
                        .Where(v => v.Id == item.Id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(v => v.DetailsFetchError, Truncate(ex.Message, 1000)), ct);

                    // Once YouTube starts throttling, every remaining video fails the same way.
                    // Back off rather than burning through the work set producing nothing.
                    if (ex.Message.Contains("429", StringComparison.Ordinal))
                    {
                        Log.Warning("Rate limited by YouTube — pausing {Seconds}s", RateLimitBackoffMs / 1000);
                        await Task.Delay(RateLimitBackoffMs, ct);
                    }
                }

                if (i < work.Count - 1 && delayMs > 0)
                {
                    await Task.Delay(delayMs, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Interrupted. Progress is saved per video — re-run to continue.");
        }
        finally
        {
            TryDelete(scratch);
        }

        Log.Information(
            "fetch-details done: {Succeeded} fetched ({NoCaptions} with no captions), {Failed} failed",
            succeeded, noCaptions, failed);

        return failed > 0 && succeeded == 0 ? 1 : 0;
    }

    private static async Task<FetchedDetails> FetchOneAsync(
        YtDlpRunner ytDlp, string videoId, string scratchDir, CancellationToken ct)
    {
        var result = await RunForSubLangAsync(ytDlp, videoId, scratchDir, "en", ct);
        var vtt = ReadAndConsumeVtt(scratchDir, videoId);

        // A handful of videos publish only the "en-orig" track. Retry for those alone rather than
        // asking for both up front: a 404 on en-orig would otherwise fail a video whose en track
        // downloaded perfectly well.
        if (vtt is null)
        {
            var fallback = await RunForSubLangAsync(ytDlp, videoId, scratchDir, "en-orig", ct);
            vtt = ReadAndConsumeVtt(scratchDir, videoId);
            if (fallback.Success)
            {
                result = fallback;
            }
        }

        if (!result.Success)
        {
            throw new InvalidOperationException(result.ErrorSummary());
        }

        var json = result.StdOutLines.FirstOrDefault(l => l.StartsWith('{'))
                   ?? throw new InvalidOperationException("yt-dlp produced no metadata line.");

        var meta = JsonSerializer.Deserialize<VideoMetadata>(json, JsonSerializerOptions.Web)
                   ?? throw new InvalidOperationException("yt-dlp metadata did not parse.");

        return new FetchedDetails(
            meta.Title,
            meta.Description,
            meta.Duration is null ? null : (int)Math.Round(meta.Duration.Value),
            ParseUploadDate(meta.Upload_Date),
            vtt);
    }

    /// <summary>One yt-dlp invocation: metadata and captions together.
    ///
    /// <paramref name="subLang"/> must be an exact track name, never a pattern. yt-dlp treats
    /// --sub-langs as a regex, and "en.*" matches all 16 English tracks a video carries
    /// (en, en-orig, and the auto-translated en-en-AU / en-en-GB / ... set) — 16 downloads of the
    /// same captions per video, which gets you rate-limited a couple of hundred videos in.</summary>
    private static Task<YtDlpResult> RunForSubLangAsync(
        YtDlpRunner ytDlp, string videoId, string scratchDir, string subLang, CancellationToken ct) =>
        ytDlp.RunAsync(
        [
            "--skip-download",
            "--no-simulate",
            "--write-auto-sub",
            "--sub-langs", subLang,
            "--sub-format", "vtt",
            "--retries", "3",
            "--retry-sleep", "exp=2:60",
            "--print", "%(.{id,title,duration,upload_date,description})j",
            "-o", "%(id)s.%(ext)s",
            "-P", scratchDir,
            $"https://www.youtube.com/watch?v={videoId}"
        ], ct);

    private static async Task StoreAsync(WineDbContext db, WorkItem item, FetchedDetails fetched, CancellationToken ct)
    {
        var hash = fetched.Description is null ? null : Sha256(fetched.Description);
        var now = DateTime.UtcNow;

        // An upstream description edit invalidates a previous extraction.
        var resetExtraction = item.ExtractionState is ExtractionState.Extracted or ExtractionState.NoWines
                              && item.DescriptionHash is not null
                              && item.DescriptionHash != hash;

        await db.Videos
            .Where(v => v.Id == item.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.Title, fetched.Title ?? item.Title)
                .SetProperty(v => v.Description, fetched.Description)
                .SetProperty(v => v.DescriptionHash, hash)
                .SetProperty(v => v.DurationSeconds, v => fetched.DurationSeconds ?? v.DurationSeconds)
                .SetProperty(v => v.PublishedAt, fetched.PublishedAt)
                .SetProperty(v => v.TranscriptVtt, fetched.Vtt)
                .SetProperty(v => v.DetailsFetchedAt, now)
                .SetProperty(v => v.DetailsFetchError, (string?)null), ct);

        if (resetExtraction)
        {
            Log.Information("{VideoId} description changed since extraction — marking Pending", item.Id);

            await db.Videos
                .Where(v => v.Id == item.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(v => v.ExtractionState, ExtractionState.Pending)
                    .SetProperty(v => v.ExtractedAt, (DateTime?)null), ct);
        }
    }

    /// <summary>Reads the downloaded VTT and removes it, so the scratch dir can't grow across 437 videos.
    /// Prefers plain <c>.en.vtt</c> over the <c>.en-orig.vtt</c> duplicate when both were written.</summary>
    private static string? ReadAndConsumeVtt(string scratchDir, string videoId)
    {
        var candidates = Directory.GetFiles(scratchDir, $"{videoId}.*.vtt");
        if (candidates.Length == 0)
        {
            return null;
        }

        var chosen = candidates.FirstOrDefault(f => f.EndsWith(".en.vtt", StringComparison.OrdinalIgnoreCase))
                     ?? candidates[0];
        var vtt = File.ReadAllText(chosen);

        foreach (var file in candidates)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Leave it; the whole scratch dir goes at the end of the run.
            }
        }

        return vtt;
    }

    private static DateTime? ParseUploadDate(string? uploadDate) =>
        DateTime.TryParseExact(uploadDate, "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

    private static string Sha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static void TryDelete(DirectoryInfo dir)
    {
        try
        {
            dir.Delete(recursive: true);
        }
        catch (IOException ex)
        {
            Log.Debug("Could not clean scratch dir {Dir}: {Error}", dir.FullName, ex.Message);
        }
    }

    private sealed record WorkItem(string Id, string Title, string? DescriptionHash, ExtractionState ExtractionState);

    private sealed record FetchedDetails(
        string? Title, string? Description, int? DurationSeconds, DateTime? PublishedAt, string? Vtt);

    private sealed record VideoMetadata
    {
        public string? Title { get; init; }
        public string? Description { get; init; }
        public double? Duration { get; init; }
        public string? Upload_Date { get; init; }
    }
}
