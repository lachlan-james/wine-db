using WineDb.Core.Extraction;

namespace WineDb.Tests;

/// <summary>These exist because the first real batch submission was rejected outright: a
/// "desc:{videoId}" custom_id fails the API's ^[a-zA-Z0-9_-]{1,64}$ rule, and one bad id rejects
/// the entire batch.</summary>
public class BatchCustomIdTests
{
    [Theory]
    [InlineData("7DNwPf5gvtw")]
    [InlineData("M-Uf6ROLusg")]   // hyphen
    [InlineData("_gNwkIqIy_g")]   // leading and embedded underscore
    [InlineData("02zgcwBt13c")]
    public void DescriptionIdsAreAcceptedByTheApiPattern(string videoId) =>
        Assert.True(BatchCustomId.IsAcceptable(BatchCustomId.ForDescription(videoId)));

    [Theory]
    [InlineData(1)]
    [InlineData(999999)]
    public void NotesIdsAreAcceptedByTheApiPattern(int wineId) =>
        Assert.True(BatchCustomId.IsAcceptable(BatchCustomId.ForNotes(wineId)));

    [Theory]
    [InlineData("7DNwPf5gvtw")]
    [InlineData("M-Uf6ROLusg")]   // round-trip must survive hyphens in the id itself
    [InlineData("_gNwkIqIy_g")]
    public void VideoIdRoundTrips(string videoId) =>
        Assert.Equal(videoId, BatchCustomId.VideoIdFrom(BatchCustomId.ForDescription(videoId)));

    [Fact]
    public void WineIdRoundTrips() =>
        Assert.Equal(4242, BatchCustomId.WineIdFrom(BatchCustomId.ForNotes(4242)));

    [Fact]
    public void PhasesDoNotReadEachOthersIds()
    {
        Assert.Null(BatchCustomId.VideoIdFrom(BatchCustomId.ForNotes(7)));
        Assert.Null(BatchCustomId.WineIdFrom(BatchCustomId.ForDescription("7DNwPf5gvtw")));
    }

    [Fact]
    public void UnrecognisedIdsReturnNullRatherThanGuessing()
    {
        Assert.Null(BatchCustomId.VideoIdFrom("7DNwPf5gvtw"));
        Assert.Null(BatchCustomId.VideoIdFrom(""));
    }

    [Theory]
    [InlineData("desc:7DNwPf5gvtw")]   // the colon that broke the first submission
    [InlineData("desc 7DNwPf5gvtw")]
    [InlineData("")]
    public void TheApiPatternRejectsWhatItShould(string customId) =>
        Assert.False(BatchCustomId.IsAcceptable(customId));

    [Fact]
    public void StaysWithinTheSixtyFourCharacterLimit()
    {
        // YouTube ids are 11 chars; the limit is nowhere near, but assert it so a future prefix
        // change can't silently blow the budget.
        Assert.True(BatchCustomId.ForDescription(new string('a', 11)).Length <= 64);
        Assert.True(BatchCustomId.ForNotes(int.MaxValue).Length <= 64);
    }
}
