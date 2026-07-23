using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Core;
using WineDb.Core.Entities;

namespace WineDb.Ingest.Commands;

/// <summary>Lists the channel with yt-dlp's flat playlist mode and upserts <see cref="Video"/> rows.
/// Free, takes seconds, safe to re-run.</summary>
public static class SyncVideosCommand
{
    public static async Task<int> RunAsync(
        WineDbContext db, YtDlpRunner ytDlp, string channelId, CliOptions opts, CancellationToken ct)
    {
        var url = $"https://www.youtube.com/channel/{channelId}/videos";

        Log.Information("Listing channel {ChannelId}", channelId);

        var result = await ytDlp.RunAsync(
            ["--flat-playlist", "--print", "%(.{id,title,duration})j", url], ct);

        if (!result.Success)
        {
            Log.Error("yt-dlp failed listing the channel: {Error}", result.ErrorSummary());
            return 1;
        }

        var listed = new List<ListedVideo>();
        foreach (var line in result.StdOutLines)
        {
            if (!line.StartsWith('{'))
            {
                continue;
            }

            var entry = JsonSerializer.Deserialize<ListedVideo>(line, JsonSerializerOptions.Web);
            if (entry?.Id is null)
            {
                Log.Warning("Skipping unparseable listing line: {Line}", Truncate(line, 200));
                continue;
            }

            listed.Add(entry);
        }

        if (opts.VideoId is not null)
        {
            listed = listed.Where(v => v.Id == opts.VideoId).ToList();
        }

        if (opts.Limit is { } limit)
        {
            listed = listed.Take(limit).ToList();
        }

        if (listed.Count == 0)
        {
            Log.Error("yt-dlp returned no videos. The channel id or the extractor is broken.");
            return 1;
        }

        var existing = await db.Videos
            .Select(v => new { v.Id, v.Title, v.DurationSeconds })
            .ToDictionaryAsync(v => v.Id, ct);

        var newVideos = listed.Where(v => !existing.ContainsKey(v.Id!)).ToList();
        var changed = listed
            .Where(v => existing.TryGetValue(v.Id!, out var e)
                        && (e.Title != v.Title || e.DurationSeconds != v.DurationSecondsInt))
            .ToList();

        Log.Information(
            "Channel has {Listed} videos: {New} new, {Changed} changed, {Unchanged} unchanged",
            listed.Count, newVideos.Count, changed.Count, listed.Count - newVideos.Count - changed.Count);

        if (opts.DryRun)
        {
            foreach (var v in newVideos.Take(20))
            {
                Log.Information("  would add {VideoId} {Title}", v.Id, Truncate(v.Title ?? "", 80));
            }

            Log.Information("Dry run — nothing written.");
            return 0;
        }

        var now = DateTime.UtcNow;

        var position = listed.Select((v, index) => (v.Id, index)).ToDictionary(x => x.Id!, x => x.index);

        foreach (var v in newVideos)
        {
            db.Videos.Add(new Video
            {
                Id = v.Id!,
                Title = v.Title ?? "(untitled)",
                DurationSeconds = v.DurationSecondsInt,
                ListingPosition = position[v.Id!],
                FirstSeenAt = now,
                LastSyncedAt = now
            });
        }

        await db.SaveChangesAsync(ct);

        foreach (var v in changed)
        {
            await db.Videos
                .Where(row => row.Id == v.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(row => row.Title, v.Title ?? "(untitled)")
                    .SetProperty(row => row.DurationSeconds, v.DurationSecondsInt)
                    .SetProperty(row => row.LastSyncedAt, now), ct);
        }

        var seenIds = listed.Select(v => v.Id!).ToList();
        await db.Videos
            .Where(row => seenIds.Contains(row.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(row => row.LastSyncedAt, now), ct);

        var total = await db.Videos.CountAsync(ct);
        Log.Information("Sync complete. {Total} videos in the database.", total);
        return 0;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private sealed record ListedVideo
    {
        public string? Id { get; init; }
        public string? Title { get; init; }

        /// <summary>yt-dlp emits duration as a JSON number that is sometimes fractional, sometimes null.</summary>
        public double? Duration { get; init; }

        public int? DurationSecondsInt => Duration is null ? null : (int)Math.Round(Duration.Value);
    }
}
