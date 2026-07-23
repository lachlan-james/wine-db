using WineDb.Core.Parsing;

namespace WineDb.Tests;

public class VttParserTests
{
    private static string Vtt(string videoId) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"{videoId}.en.vtt"));

    [Fact]
    public void DeDuplicatesTheRollingTwoLineWindow()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        // Every line yt-dlp emits appears twice: once as the new line with inline word timings,
        // once as plain carry-over in the following cue. Neither should survive twice.
        var texts = lines.Select(l => l.Text).ToList();
        Assert.Equal(texts.Distinct().Count(), texts.Count);

        for (var i = 1; i < texts.Count; i++)
        {
            Assert.NotEqual(texts[i - 1], texts[i]);
        }
    }

    [Fact]
    public void StripsInlineTimingMarkup()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        Assert.All(lines, l =>
        {
            Assert.DoesNotContain("<c>", l.Text);
            Assert.DoesNotContain("</c>", l.Text);
            Assert.DoesNotContain("<0", l.Text);
            Assert.DoesNotContain("align:", l.Text);
            Assert.DoesNotContain("position:", l.Text);
        });
    }

    [Fact]
    public void SkipsTheWebVttHeader()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        Assert.DoesNotContain(lines, l => l.Text.Contains("WEBVTT"));
        Assert.DoesNotContain(lines, l => l.Text.StartsWith("Kind:", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Text.StartsWith("Language:", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadsTheOpeningLineWithItsTimestamp()
    {
        var first = VttParser.Parse(Vtt(Fixtures.CurrentFormat))[0];

        Assert.Equal(0, first.StartSeconds);
        Assert.Equal("Look, blind tasting wine is, let's be", first.Text);
    }

    [Fact]
    public void TimestampsIncreaseMonotonically()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        for (var i = 1; i < lines.Count; i++)
        {
            Assert.True(lines[i].StartSeconds >= lines[i - 1].StartSeconds);
        }
    }

    [Fact]
    public void SliceReturnsOnlyTheRequestedSegment()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        // Wine 1 in this video runs 00:47 to 02:55.
        var slice = VttParser.Slice(lines, 47, 175);

        Assert.NotEmpty(slice);
        Assert.DoesNotContain("blind tasting wine is, let's be", slice); // 00:00, before the wine
        Assert.All(lines.Where(l => l.StartSeconds is >= 47 and < 175),
            l => Assert.Contains(l.Text, slice));
    }

    [Fact]
    public void SliceBoundariesDoNotOverlap()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.CurrentFormat));

        // Segments are back-to-back, so an inclusive end would file boundary lines under two wines.
        // Take the boundary from a cue that actually exists rather than a round number.
        var boundarySecond = lines[lines.Count / 2].StartSeconds;
        var onBoundary = lines.Where(l => l.StartSeconds == boundarySecond).Select(l => l.Text).ToList();

        var before = VttParser.Slice(lines, 0, boundarySecond);
        var after = VttParser.Slice(lines, boundarySecond, boundarySecond + 60);

        Assert.NotEmpty(onBoundary);
        Assert.All(onBoundary, text =>
        {
            Assert.Contains(text, after);
            Assert.DoesNotContain(text, before);
        });
    }

    [Fact]
    public void SliceIsEmptyWhenNothingFallsInRange() =>
        Assert.Equal(string.Empty, VttParser.Slice(Vtt(Fixtures.CurrentFormat), 99_000, 99_100));

    [Fact]
    public void ParsesAShortEndToEnd()
    {
        var lines = VttParser.Parse(Vtt(Fixtures.NoWines));

        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.NotEmpty(l.Text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("WEBVTT\nKind: captions\nLanguage: en\n")]
    public void HandlesEmptyOrHeaderOnlyInput(string? vtt) => Assert.Empty(VttParser.Parse(vtt));

    [Fact]
    public void DecodesHtmlEntities()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:02.000
            fish &amp; chips &lt;yes&gt;
            """;

        Assert.Equal("fish & chips <yes>", VttParser.Parse(vtt).Single().Text);
    }

    [Fact]
    public void HandlesTimestampsWithoutAnHoursComponent()
    {
        const string vtt = """
            WEBVTT

            01:30.000 --> 01:35.000
            no hours component here
            """;

        Assert.Equal(90, VttParser.Parse(vtt).Single().StartSeconds);
    }

    [Fact]
    public void HalvesTheTokenCountVersusReadingEveryLine()
    {
        var raw = Vtt(Fixtures.CurrentFormat);
        var cleaned = string.Join(' ', VttParser.Parse(raw).Select(l => l.Text));

        // The saving here is what keeps pass 2 affordable.
        Assert.True(cleaned.Length < raw.Length / 3,
            $"expected a large reduction, got {cleaned.Length} from {raw.Length}");
    }
}
