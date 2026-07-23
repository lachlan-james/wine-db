using System.Text;
using System.Text.RegularExpressions;

namespace WineDb.Core.Parsing;

/// <summary>Strips the affiliate/social boilerplate that every Bottle Shock description carries,
/// before the description is sent to the model. Deterministic C#, cuts input tokens ~40%.
///
/// The one rule that matters: <em>never drop a product URL</em>. Those slugs encode vintage,
/// producer and grape, and are a useful cross-check against the timestamp label.</summary>
public static partial class DescriptionCleaner
{
    /// <summary>Boilerplate that is appended <em>inline</em> to a line that also carries real content,
    /// so it has to be cut out of the line rather than taking the line with it.</summary>
    private static readonly Regex[] InlineNoise =
    [
        WeAreThirstyRegex(),
        JoinDiscordInlineRegex()
    ];

    /// <summary>A line containing any of these is boilerplate in its entirety.
    /// Note <c>differentdrop.com/collections</c> is the shop-wide affiliate link — the per-wine
    /// <c>differentdrop.com/products</c> URLs must survive, so this is matched on path, not domain.</summary>
    private static readonly string[] BoilerplateUrls =
    [
        "geni.us",
        "ko-fi.com",
        "buymeacoffee.com",
        "discord.gg",
        "instagram.com",
        "bottleshock.tv",
        "differentdrop.com/collections"
    ];

    private static readonly string[] BoilerplateHeadings =
    [
        "WHAT WINE GLASSES DO WE USE?",
        "Hit That Subscribe",
        "JOIN THE GROWING WINE COMMUNITY ON DISCORD",
        "DIFFERENT DROP COLLECTION",
        "Learn More About Us:",
        "Instagram:"
    ];

    private static readonly string[] AddressHeadings =
    [
        "Want To Send In Some Wine For Review",
        "WANNA SEND US STUFF"
    ];

    /// <summary>The mailing address is a handful of short unlabelled lines. Bound how many we're
    /// willing to swallow so a malformed description can't cost us the wine lineup.</summary>
    private const int MaxAddressLines = 6;

    public static string Clean(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return string.Empty;
        }

        var text = HashtagWallRegex().Replace(description.Replace("\r\n", "\n"), " ");
        var lines = text.Split('\n');
        var kept = new List<string>(lines.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            foreach (var noise in InlineNoise)
            {
                line = noise.Replace(line, string.Empty);
            }

            // Trim both ends: cutting an inline plug off the front of a line leaves it indented.
            line = line.Trim();

            if (line.Length == 0)
            {
                kept.Add(string.Empty);
                continue;
            }

            if (StartsAddressBlock(line))
            {
                i = SkipAddressBlock(lines, i);
                continue;
            }

            if (IsBoilerplate(line))
            {
                continue;
            }

            kept.Add(line);
        }

        return Collapse(kept);
    }

    private static bool StartsAddressBlock(string line) =>
        AddressHeadings.Any(h => line.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the index of the last line consumed by the address block.</summary>
    private static int SkipAddressBlock(string[] lines, int headerIndex)
    {
        var i = headerIndex + 1;

        // The block sometimes starts immediately after the heading and sometimes after a blank line.
        while (i < lines.Length && lines[i].Trim().Length == 0)
        {
            i++;
        }

        var consumed = 0;
        while (i < lines.Length && consumed < MaxAddressLines)
        {
            var line = lines[i].Trim();

            // Anything structured is not part of an address — stop before we eat something useful.
            if (line.Length == 0
                || line.Contains("http", StringComparison.OrdinalIgnoreCase)
                || TimestampIndex.LooksLikeTimestampLine(line))
            {
                break;
            }

            i++;
            consumed++;
        }

        return i - 1;
    }

    private static bool IsBoilerplate(string line) =>
        BoilerplateUrls.Any(u => line.Contains(u, StringComparison.OrdinalIgnoreCase))
        || BoilerplateHeadings.Any(h => line.Contains(h, StringComparison.OrdinalIgnoreCase))
        || SocialHandleRegex().IsMatch(line);

    private static string Collapse(List<string> lines)
    {
        var builder = new StringBuilder();
        var blankRun = 0;

        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                blankRun++;
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(blankRun > 0 ? "\n\n" : "\n");
            }

            builder.Append(line);
            blankRun = 0;
        }

        return builder.ToString();
    }

    /// <summary>Matches the trailing hashtag wall — three or more tags in a row. The threshold
    /// matters: descriptions contain <c>Wine #1 - https://...</c> and <c>#1 -  2020 Turon</c>,
    /// and a naive <c>#\w+</c> would eat the wine numbering.</summary>
    [GeneratedRegex(@"(?:#[^\s#]+[ \t]*){3,}")]
    private static partial Regex HashtagWallRegex();

    [GeneratedRegex(@"We'?re Thirsty!\s*Buy Us A Glass Of Wine!?:?\s*https?://\S+",
        RegexOptions.IgnoreCase)]
    private static partial Regex WeAreThirstyRegex();

    [GeneratedRegex(@"Join Our Discord Server:?\s*https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex JoinDiscordInlineRegex();

    [GeneratedRegex(@"^@[A-Za-z0-9_.]+$")]
    private static partial Regex SocialHandleRegex();
}
