using WineDb.Core.Parsing;

namespace WineDb.Tests;

public class TimestampIndexTests
{
    [Fact]
    public void ParsesTheCurrentFormatIndex_IncludingNonWineEntries()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.CurrentFormat));

        Assert.Equal(9, entries.Count);
        Assert.Equal(new TimestampEntry(0, "Introduction!"), entries[0]);
        Assert.Equal(new TimestampEntry(47, "2024 Prophet's Rock Pinot Gris"), entries[1]);
        Assert.Equal(new TimestampEntry(523, "2022 La Ferme de Sato Sous Bois Cabernet Franc"), entries[6]);
        Assert.Equal(new TimestampEntry(642, "Group Chat!"), entries[7]);
        Assert.Equal(new TimestampEntry(1193, "Wine Of The Week!"), entries[8]);
    }

    [Fact]
    public void ParsesTheOlderTimestampsVariant()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.OlderFormat));

        Assert.Equal(6, entries.Count);
        Assert.Equal(45, entries[1].Seconds);
        Assert.Equal("2020 Turon (Adelaide Hills) Chardonnay", entries[1].Label);
        Assert.Equal("Goodbye", entries[^1].Label);
    }

    [Fact]
    public void ReturnsNothingWhenTheDescriptionHasNoIndex()
    {
        // The oldest format lists wines with no timestamps at all — those videos get identity
        // but can never get per-wine tasting notes.
        Assert.Empty(TimestampIndex.Parse(Fixtures.Description(Fixtures.OldestFormat)));
    }

    [Theory]
    [InlineData("00:00 - Intro", 0)]
    [InlineData("07:23 - A Wine", 443)]
    [InlineData("1:23:45 - A Long Video", 5025)]
    [InlineData("  10:42 – En Dash Separator  ", 642)]
    public void ParsesTimestampVariants(string line, int expectedSeconds) =>
        Assert.Equal(expectedSeconds, TimestampIndex.Parse(line).Single().Seconds);

    [Theory]
    [InlineData("Wine #1 - https://example.com/2024-something")]
    [InlineData("BUY THE WINES:")]
    [InlineData("Six bottles from Central Otago, all sitting between $52 and $95")]
    public void IgnoresLinesThatAreNotIndexEntries(string line) =>
        Assert.Empty(TimestampIndex.Parse(line));

    [Fact]
    public void EndSecondsIsTheNextWine()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.CurrentFormat));

        // 00:47 Prophet's Rock runs until 02:55 Rippon.
        Assert.Equal(175, TimestampIndex.ResolveEndSeconds(entries, 47, 1220));
    }

    [Fact]
    public void EndSecondsIsTheNextNonWineEntry_ForTheLastWineInTheLineup()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.CurrentFormat));

        // 08:43 Cabernet Franc is the last wine; its segment ends at 10:42 "Group Chat!",
        // not at the end of the video.
        Assert.Equal(642, TimestampIndex.ResolveEndSeconds(entries, 523, 1220));
    }

    [Fact]
    public void EndSecondsFallsBackToVideoDuration_WhenNothingFollows()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.CurrentFormat));

        Assert.Equal(1220, TimestampIndex.ResolveEndSeconds(entries, 1193, 1220));
    }

    [Fact]
    public void EndSecondsFallsBackToDefaultSegment_WhenDurationIsUnknown()
    {
        var entries = TimestampIndex.Parse(Fixtures.Description(Fixtures.CurrentFormat));

        Assert.Equal(1193 + TimestampIndex.DefaultSegmentSeconds,
            TimestampIndex.ResolveEndSeconds(entries, 1193, null));
    }

    [Fact]
    public void EndSecondsIgnoresDurationThatPrecedesTheStart()
    {
        Assert.Equal(500 + TimestampIndex.DefaultSegmentSeconds,
            TimestampIndex.ResolveEndSeconds([], 500, 100));
    }

    [Fact]
    public void EndSecondsToleratesAnOutOfOrderIndex()
    {
        List<TimestampEntry> entries = [new(600, "Later"), new(100, "Earlier"), new(300, "Middle")];

        Assert.Equal(300, TimestampIndex.ResolveEndSeconds(entries, 100, 1000));
    }
}
