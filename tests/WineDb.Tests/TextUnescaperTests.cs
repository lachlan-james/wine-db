using WineDb.Core.Parsing;

namespace WineDb.Tests;

/// <summary>The repair normalize-text performs. Fixtures are real column values: the escaped
/// verdicts came out of the live database, and so did the descriptor arrays that must be left
/// alone.</summary>
public class TextUnescaperTests
{
    [Fact]
    public void DecodesTheEscapesThatWereShowingInTheUi()
    {
        Assert.Equal(
            "Mixed reception — one taster found it a delight.",
            TextUnescaper.Unescape("Mixed reception \\u2014 one taster found it a delight."));

        Assert.Equal(
            "Divisive ‑ seen as good quality but too textural.",
            TextUnescaper.Unescape("Divisive \\u2011 seen as good quality but too textural."));
    }

    [Fact]
    public void IsIdempotent()
    {
        var once = TextUnescaper.Unescape("Loved it \\u2014 juicy and long.");
        Assert.Equal(once, TextUnescaper.Unescape(once));
    }

    /// <summary>A backslash-u that isn't a four-hex-digit escape is somebody's actual text, not a
    /// half-written escape, and decoding it would be inventing a character.</summary>
    [Theory]
    [InlineData(@"a windows path C:\users\wine")]
    [InlineData(@"\u12 is not an escape")]
    [InlineData(@"trailing \u")]
    [InlineData(@"\uZZZZ")]
    public void LeavesTextThatOnlyLooksLikeAnEscapeAlone(string text) =>
        Assert.Equal(text, TextUnescaper.Unescape(text));

    [Fact]
    public void LeavesNullAndEmptyAlone()
    {
        Assert.Null(TextUnescaper.Unescape(null));
        Assert.Equal("", TextUnescaper.Unescape(""));
    }

    /// <summary>These three rows are the whole reason the descriptor path parses the JSON instead of
    /// running the decoder over the raw column: <c>\u0027</c> here is the serializer's own escaping
    /// of an apostrophe, already correct, and rewriting it would corrupt a working row.</summary>
    [Theory]
    [InlineData("""["cat\u0027s pee","grassy"]""")]
    [InlineData("""["pale ros\u00E9","savoury"]""")]
    public void LeavesLegitimatelyEscapedDescriptorArraysUntouched(string json) =>
        Assert.Equal(json, TextUnescaper.UnescapeJsonArray(json));

    /// <summary>A descriptor whose <em>text</em> carries the escape — the backslash is doubled in
    /// the stored JSON — does get repaired, and comes back as a valid array.</summary>
    [Fact]
    public void RepairsDescriptorsWhoseTextCarriesTheEscape()
    {
        var repaired = TextUnescaper.UnescapeJsonArray("""["oaky \\u2014 heavily","citrus"]""");

        Assert.Equal("""["oaky \u2014 heavily","citrus"]""", repaired);
        Assert.Contains("—", System.Text.Json.JsonSerializer.Deserialize<List<string>>(repaired!)![0]);
    }

    [Fact]
    public void LeavesUnparseableDescriptorsAloneRatherThanGuessing()
    {
        const string notAnArray = "{ not json at all";
        Assert.Equal(notAnArray, TextUnescaper.UnescapeJsonArray(notAnArray));
    }
}
