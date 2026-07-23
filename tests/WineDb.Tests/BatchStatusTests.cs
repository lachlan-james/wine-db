using WineDb.Ingest.Extraction;

namespace WineDb.Tests;

/// <summary>The SDK's ProcessingStatus stringifies to raw JSON, quotes and all. Comparing that to
/// "ended" never matches, and the batch poller spins forever instead of collecting results that
/// have already been paid for.</summary>
public class BatchStatusTests
{
    [Theory]
    [InlineData("\"ended\"", "ended")]
    [InlineData("\"in_progress\"", "in_progress")]
    [InlineData("ended", "ended")]
    [InlineData("  \"ENDED\"  ", "ended")]
    public void NormalizesQuotedAndUnquotedStatuses(string raw, string expected) =>
        Assert.Equal(expected, WineExtractor.NormalizeStatus(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FallsBackForMissingStatus(string? raw) =>
        Assert.Equal("unknown", WineExtractor.NormalizeStatus(raw));
}
