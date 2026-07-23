using System.Globalization;
using System.Text.RegularExpressions;

namespace WineDb.Core.Parsing;

/// <summary>One line of a description's timestamp index, e.g. <c>00:47 - 2024 Prophet's Rock Pinot Gris</c>.
/// Non-wine entries (<c>Introduction!</c>, <c>Group Chat!</c>) are kept: they are what bounds the
/// last wine's segment.</summary>
public sealed record TimestampEntry(int Seconds, string Label);

public static partial class TimestampIndex
{
    /// <summary>Fallback segment length when a wine is the last entry and the video duration is unknown.</summary>
    public const int DefaultSegmentSeconds = 180;

    public static IReadOnlyList<TimestampEntry> Parse(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return [];
        }

        var entries = new List<TimestampEntry>();

        foreach (var line in description.Replace("\r\n", "\n").Split('\n'))
        {
            var match = TimestampLineRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var hours = match.Groups[1].Success
                ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
                : 0;
            var minutes = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var seconds = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);

            entries.Add(new TimestampEntry(
                (hours * 3600) + (minutes * 60) + seconds,
                match.Groups[4].Value.Trim()));
        }

        return entries;
    }

    /// <summary>Where a wine's transcript slice ends. Derived here rather than asked of the model —
    /// deterministic beats plausible.
    ///
    /// The boundary is simply the next entry in the index, whether that's the next wine or a
    /// non-wine entry like <c>Group Chat!</c>. Falls back to the video duration, then to
    /// <see cref="DefaultSegmentSeconds"/>.</summary>
    public static int ResolveEndSeconds(
        IReadOnlyList<TimestampEntry> entries, int startSeconds, int? videoDurationSeconds)
    {
        // Smallest start strictly greater than this wine's, rather than "the next line", so a
        // description that lists its index out of order still resolves sensibly.
        var next = entries
            .Where(e => e.Seconds > startSeconds)
            .Select(e => (int?)e.Seconds)
            .DefaultIfEmpty(null)
            .Min();

        if (next is { } boundary)
        {
            return boundary;
        }

        return videoDurationSeconds is { } duration && duration > startSeconds
            ? duration
            : startSeconds + DefaultSegmentSeconds;
    }

    internal static bool LooksLikeTimestampLine(string line) => TimestampLineRegex().IsMatch(line);

    /// <summary>`[h:]mm:ss - Label`. The separator varies across the back catalogue, hence the dash class.</summary>
    [GeneratedRegex(@"^\s*(?:(\d{1,2}):)?(\d{1,2}):(\d{2})\s*[-–—]\s*(.+?)\s*$")]
    private static partial Regex TimestampLineRegex();
}
