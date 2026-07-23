using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WineDb.Core.Parsing;

/// <summary>One spoken line, attributed to the cue that introduced it.</summary>
public sealed record TranscriptLine(int StartSeconds, string Text);

/// <summary>Turns a yt-dlp auto-caption VTT into de-duplicated lines, and slices them by time.
///
/// yt-dlp emits a rolling two-line window: each cue repeats the previous line as plain text and
/// adds the new line carrying inline per-word timing markup, with a 10ms filler cue in between.
/// Reading it naively yields every line twice — which on pass 2, the expensive pass, is double the
/// bill for no extra information.</summary>
public static partial class VttParser
{
    public static IReadOnlyList<TranscriptLine> Parse(string? vtt)
    {
        if (string.IsNullOrWhiteSpace(vtt))
        {
            return [];
        }

        var lines = new List<TranscriptLine>();
        var lastEmitted = string.Empty;
        var cueStart = -1;

        foreach (var raw in vtt.Replace("\r\n", "\n").Split('\n'))
        {
            var timing = CueTimingRegex().Match(raw);
            if (timing.Success)
            {
                cueStart = ToSeconds(timing);
                continue;
            }

            if (cueStart < 0)
            {
                // Still in the WEBVTT header.
                continue;
            }

            var text = CleanCueText(raw);

            // The carry-over line repeats what we already have; only the new line differs.
            if (text.Length == 0 || string.Equals(text, lastEmitted, StringComparison.Ordinal))
            {
                continue;
            }

            lines.Add(new TranscriptLine(cueStart, text));
            lastEmitted = text;
        }

        return lines;
    }

    /// <summary>The transcript between two points, as a single block of prose.
    /// <paramref name="endSeconds"/> is exclusive — segments are back-to-back, so an inclusive end
    /// would put each boundary line in two wines' notes.</summary>
    public static string Slice(IReadOnlyList<TranscriptLine> lines, int startSeconds, int endSeconds)
    {
        var builder = new StringBuilder();

        foreach (var line in lines)
        {
            if (line.StartSeconds < startSeconds || line.StartSeconds >= endSeconds)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(line.Text);
        }

        return builder.ToString();
    }

    public static string Slice(string? vtt, int startSeconds, int endSeconds) =>
        Slice(Parse(vtt), startSeconds, endSeconds);

    private static string CleanCueText(string raw)
    {
        // Strip tags before decoding entities, so a decoded &lt; can't be read as markup.
        var stripped = MarkupRegex().Replace(raw, string.Empty);
        var decoded = WebUtility.HtmlDecode(stripped);

        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    private static int ToSeconds(Match timing)
    {
        var hours = timing.Groups[1].Success
            ? int.Parse(timing.Groups[1].Value, CultureInfo.InvariantCulture)
            : 0;
        var minutes = int.Parse(timing.Groups[2].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(timing.Groups[3].Value, CultureInfo.InvariantCulture);

        return (hours * 3600) + (minutes * 60) + seconds;
    }

    /// <summary>`[hh:]mm:ss.mmm --> [hh:]mm:ss.mmm`, ignoring the trailing `align:`/`position:` settings.</summary>
    [GeneratedRegex(@"^\s*(?:(\d+):)?(\d{1,2}):(\d{2})[.,]\d{3}\s*-->\s*(?:\d+:)?\d{1,2}:\d{2}[.,]\d{3}")]
    private static partial Regex CueTimingRegex();

    /// <summary>Inline word timings and cue spans: `&lt;00:00:43.600&gt;`, `&lt;c&gt;`, `&lt;/c&gt;`.
    /// A literal &lt; in speech arrives as `&amp;lt;`, so this can't eat real text.</summary>
    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex MarkupRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
