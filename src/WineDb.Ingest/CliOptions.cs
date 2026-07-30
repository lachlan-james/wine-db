namespace WineDb.Ingest;

/// <summary>Hand-rolled arg parsing. A handful of verbs and three flags doesn't justify a
/// command-line framework.</summary>
public sealed class CliOptions
{
    public required string Command { get; init; }
    public bool DryRun { get; init; }
    public bool Force { get; init; }
    public int? Limit { get; init; }

    /// <summary>Restrict the work set to a single video id — handy for trialling one video.</summary>
    public string? VideoId { get; init; }

    public static CliOptions? Parse(string[] args)
    {
        string? command = null;
        bool dryRun = false, force = false;
        int? limit = null;
        string? videoId = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (!arg.StartsWith('-'))
            {
                if (command is not null)
                {
                    Console.Error.WriteLine($"Unexpected argument '{arg}'.");
                    return null;
                }

                command = arg;
                continue;
            }

            var (name, inlineValue) = SplitFlag(arg);

            switch (name)
            {
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--limit":
                    var limitText = inlineValue ?? Next(args, ref i);
                    if (!int.TryParse(limitText, out var parsed) || parsed <= 0)
                    {
                        Console.Error.WriteLine("--limit needs a positive integer.");
                        return null;
                    }

                    limit = parsed;
                    break;
                case "--video":
                    videoId = inlineValue ?? Next(args, ref i);
                    if (string.IsNullOrWhiteSpace(videoId))
                    {
                        Console.Error.WriteLine("--video needs a YouTube video id.");
                        return null;
                    }

                    break;
                case "--help" or "-h":
                    return null;
                default:
                    Console.Error.WriteLine($"Unknown option '{name}'.");
                    return null;
            }
        }

        if (command is null)
        {
            return null;
        }

        return new CliOptions
        {
            Command = command,
            DryRun = dryRun,
            Force = force,
            Limit = limit,
            VideoId = videoId
        };
    }

    private static (string Name, string? Value) SplitFlag(string arg)
    {
        var eq = arg.IndexOf('=');
        return eq < 0 ? (arg, null) : (arg[..eq], arg[(eq + 1)..]);
    }

    private static string? Next(string[] args, ref int i) => ++i < args.Length ? args[i] : null;

    public static void PrintUsage()
    {
        Console.Error.WriteLine(
            """
            Usage: dotnet run --project src/WineDb.Ingest -- <command> [options]

            Commands:
              migrate         Apply pending EF Core migrations and exit.
              sync-videos     List the channel via yt-dlp and upsert Video rows. No LLM spend.
              fetch-details   Fetch description + auto-caption VTT for videos missing them. No LLM spend.
              extract-wines   Pass 1: description -> wines, via the Claude API. SPENDS MONEY.
                              Always run with --dry-run first.
              extract-notes   Pass 2: transcript slice -> tasting notes, via the Claude API. SPENDS MONEY.
                              Always run with --dry-run first.
              score-verdicts  Pass 3: verdict -> 0-5 enthusiasm score, via the Claude API (Haiku).
                              SPENDS MONEY (~$0.30 for the lot). Trial with --limit 20 first.
              relabel-wines   Recompute wine labels from the timestamp index. No LLM spend.
              normalize-grapes Split each wine's grape string into canonical varieties. No LLM spend.
              normalize-text  Decode leftover \uXXXX escapes in notes, verdicts and descriptors.
                              No LLM spend. Run before score-verdicts.
              sync-retail     Refresh the retailer's catalogue and re-price each wine's purchase
                              link against it. ~13 HTTP requests, no LLM spend.
              refresh         Everything above, in order, over only what is new: sync-videos,
                              fetch-details, both extract passes, normalize-grapes, sync-retail.
                              SPENDS MONEY, and refuses a backfill-sized work set without --force.

            Options:
              --dry-run       Print the work set and exit without changing anything.
              --limit N       Process at most N items (videos, or wines for extract-notes;
                              catalogue pages for sync-retail).
              --force         Redo work already marked done.
              --video ID      Restrict the work set to one YouTube video id.
            """);
    }
}
