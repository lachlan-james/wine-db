using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;
using WineDb.Ingest.Extraction;
using WineDb.Ingest.Retail;

namespace WineDb.Ingest.Commands;

/// <summary>M5 — pick up new videos and run the whole chain over only what is new.
///
/// Every step already skips completed work, so this is the existing commands in order, in one
/// process: sync-videos -> fetch-details -> extract-wines -> extract-notes -> normalize-grapes ->
/// normalize-text -> score-verdicts -> sync-retail.
///
/// `scripts/import-wines.sh` remains the interactive path — it confirms before each
/// paid step. This is the unattended one, and it refuses to spend more than a weekly-refresh
/// amount without <c>--force</c> so "refresh" can never quietly become a $13 backfill.</summary>
public static class RefreshCommand
{
    /// <summary>A week of uploads is one or two videos. Anything past this is a backfill, not a
    /// refresh — stop and make the operator run the script that shows the cost and asks.</summary>
    private const int MaxVideosWithoutForce = 25;

    /// <summary>Six wines a video, so the same handful of videos' worth of pass 2 work.</summary>
    private const int MaxWinesWithoutForce = 150;

    public static async Task<int> RunAsync(
        WineDbContext db,
        YtDlpRunner ytDlp,
        string channelId,
        int delayMs,
        Lazy<WineExtractor> wineExtractor,
        Lazy<NotesExtractor> notesExtractor,
        Lazy<VerdictScorer> scorer,
        PricingSettings pricing,
        ScoringPricing scoringPricing,
        Lazy<ShopifyCatalogue> catalogue,
        CliOptions opts,
        CancellationToken ct)
    {
        Log.Information("refresh: sync-videos");
        var code = await SyncVideosCommand.RunAsync(db, ytDlp, channelId, opts, ct);
        if (code != 0)
        {
            return code;
        }

        Log.Information("refresh: fetch-details");
        code = await FetchDetailsCommand.RunAsync(db, ytDlp, delayMs, opts, ct);
        if (code != 0)
        {
            return code;
        }

        if (!await PaidWorkIsRefreshSizedAsync(db, opts, ct))
        {
            return 2;
        }

        Log.Information("refresh: extract-wines (PAID)");
        code = await ExtractWinesCommand.RunAsync(db, wineExtractor.Value, pricing, opts, ct);
        if (code != 0)
        {
            return code;
        }

        Log.Information("refresh: extract-notes (PAID)");
        code = await ExtractNotesCommand.RunAsync(db, notesExtractor.Value, pricing, opts, ct);
        if (code != 0)
        {
            return code;
        }

        Log.Information("refresh: normalize-grapes");
        code = await NormalizeGrapesCommand.RunAsync(db, opts, ct);
        if (code != 0)
        {
            return code;
        }

        // A verdict carrying a literal \uXXXX escape is corrupted input to the scoring pass, so the
        // free repair runs before the paid pass rather than after it.
        Log.Information("refresh: normalize-text");
        code = await NormalizeTextCommand.RunAsync(db, opts, ct);
        if (code != 0)
        {
            return code;
        }

        // Cents for a week's wines, and without it the new ones are the only unscored rows in a
        // "Most loved" list — which reads as the model disliking them.
        Log.Information("refresh: score-verdicts (PAID)");
        code = await ScoreVerdictsCommand.RunAsync(db, scorer.Value, scoringPricing, opts, ct);
        if (code != 0)
        {
            return code;
        }

        // New wines arrive with a purchase URL and no price; without this they show as "unknown"
        // in the UI until the next manual sync-retail. It is free and ~13 requests.
        Log.Information("refresh: sync-retail");
        return await SyncRetailCommand.RunAsync(db, catalogue.Value, opts, ct);
    }

    /// <summary>Counts what the two expensive passes would pick up, before either of them is called.
    /// Returns false when the work set is backfill-sized and <c>--force</c> was not passed.
    ///
    /// Scoring is not counted: it is a fraction of a cent per wine and can only follow work these
    /// two produce, so bounding them bounds it.</summary>
    private static async Task<bool> PaidWorkIsRefreshSizedAsync(
        WineDbContext db, CliOptions opts, CancellationToken ct)
    {
        var videos = await db.Videos
            .CountAsync(v => v.Description != null
                             && (v.ExtractionState == ExtractionState.Pending
                                 || v.ExtractionState == ExtractionState.Failed), ct);

        var wines = await db.Wines
            .CountAsync(w => w.NotesExtractedAt == null
                             && w.StartSeconds != null
                             && w.Video!.TranscriptVtt != null, ct);

        Log.Information("refresh: {Videos} video(s) to extract, {Wines} wine(s) to annotate", videos, wines);

        if (opts.Force || opts.DryRun || (videos <= MaxVideosWithoutForce && wines <= MaxWinesWithoutForce))
        {
            return true;
        }

        Log.Error(
            "refresh: {Videos} videos / {Wines} wines is a backfill, not a refresh. "
            + "Run ./scripts/import-wines.sh (it prices each step and asks first), "
            + "or re-run with --force if you meant it.",
            videos, wines);

        return false;
    }
}
