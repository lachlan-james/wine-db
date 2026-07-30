using System.Text.Json;
using WineDb.Core.Entities;
using WineDb.Core.Extraction;
using WineDb.Ingest.Extraction;

namespace WineDb.Tests;

/// <summary>Pass 3 plumbing. Deliberately no assertions on what a given verdict <em>scores</em> —
/// the model is nondeterministic and snapshotting its judgement would be a brittle test of business
/// logic. What is tested is everything that would cost money or corrupt data if it broke.</summary>
public class VerdictScoringTests
{
    private static Wine W(string? verdict = "Loved it.") => new()
    {
        Id = 1,
        VideoId = "v1",
        RawLabel = "wine",
        NormalizedKey = "k",
        Verdict = verdict,
    };

    /// <summary>Structured outputs reject numerical constraints the same way they reject
    /// <c>maxItems</c> on an array, and one bad keyword rejects the whole batch at submission —
    /// which on 1,253 requests is the entire pass. The 0-5 range is an enum for exactly this reason.</summary>
    [Fact]
    public void SchemaCarriesNoKeywordStructuredOutputsWillReject()
    {
        var json = JsonSerializer.Serialize(VerdictScoringSchema.Build());

        Assert.DoesNotContain("minimum", json);
        Assert.DoesNotContain("maximum", json);
        Assert.DoesNotContain("maxItems", json);
        Assert.Contains("\"enum\"", json);
    }

    [Fact]
    public void SchemaRequiresEveryPropertyAndForbidsExtras()
    {
        var schema = VerdictScoringSchema.Build();
        var required = schema["required"].EnumerateArray().Select(e => e.GetString()).ToList();

        Assert.False(schema["additionalProperties"].GetBoolean());
        Assert.Equal(
            ["enthusiasm", "unanimous", "divisive", "best_of_flight", "would_buy", "cellarworthy"],
            required);
    }

    [Fact]
    public void FlagsRoundTripThroughTheEnum()
    {
        var flags = VerdictScoreWriter.ToFlags(new VerdictScoringResult
        {
            Divisive = true,
            WouldBuy = true,
        });

        Assert.Equal(EnthusiasmFlags.Divisive | EnthusiasmFlags.WouldBuy, flags);
        Assert.True(flags.HasFlag(EnthusiasmFlags.Divisive));
        Assert.False(flags.HasFlag(EnthusiasmFlags.Unanimous));
    }

    [Fact]
    public void NoFlagsIsNoneRatherThanNull() =>
        Assert.Equal(EnthusiasmFlags.None, VerdictScoreWriter.ToFlags(new VerdictScoringResult()));

    /// <summary>A 0 is a real answer, so it is stamped like any other — otherwise every re-run pays
    /// again for the wines the model liked least.</summary>
    [Fact]
    public void ScoringAZeroStillStampsScoredAt()
    {
        var wine = W();
        var now = new DateTime(2026, 7, 28, 0, 0, 0, DateTimeKind.Utc);

        VerdictScoreWriter.Apply(wine, new VerdictScoringResult { Enthusiasm = 0 }, now);

        Assert.Equal(0, wine.Enthusiasm);
        Assert.Equal(now, wine.ScoredAt);
    }

    [Fact]
    public void OutOfRangeScoresAreClampedRatherThanStored()
    {
        var high = W();
        VerdictScoreWriter.Apply(high, new VerdictScoringResult { Enthusiasm = 9 }, DateTime.UtcNow);
        Assert.Equal(5, high.Enthusiasm);

        var low = W();
        VerdictScoreWriter.Apply(low, new VerdictScoringResult { Enthusiasm = -2 }, DateTime.UtcNow);
        Assert.Equal(0, low.Enthusiasm);
    }

    [Fact]
    public void DescriptorsParseAndBadOnesDoNotThrow()
    {
        Assert.Equal(["citrus", "high acid"], VerdictScoreWriter.ParseDescriptors("""["citrus","high acid"]"""));
        Assert.Empty(VerdictScoreWriter.ParseDescriptors(null));
        Assert.Empty(VerdictScoreWriter.ParseDescriptors("not json"));
    }

    [Fact]
    public void ParsesTheModelsJsonIntoTheResult()
    {
        var result = VerdictScorer.ParseResult(
            """{"enthusiasm":4,"unanimous":true,"divisive":false,"best_of_flight":false,"would_buy":true,"cellarworthy":false}""");

        Assert.Equal(4, result.Enthusiasm);
        Assert.True(result.Unanimous);
        Assert.True(result.WouldBuy);
        Assert.False(result.Divisive);
    }

    [Fact]
    public void VerdictIdsAreAcceptedByTheApiPatternAndRoundTrip()
    {
        Assert.True(BatchCustomId.IsAcceptable(BatchCustomId.ForVerdict(1253)));
        Assert.Equal(1253, BatchCustomId.WineIdFromVerdict(BatchCustomId.ForVerdict(1253)));
    }

    /// <summary>Three phases now share one id space. A scoring result must never be applied as a
    /// notes result, or the wrong pass writes to the wrong column.</summary>
    [Fact]
    public void PhasesDoNotReadEachOthersIds()
    {
        Assert.Null(BatchCustomId.WineIdFromVerdict(BatchCustomId.ForNotes(7)));
        Assert.Null(BatchCustomId.WineIdFrom(BatchCustomId.ForVerdict(7)));
        Assert.Null(BatchCustomId.VideoIdFrom(BatchCustomId.ForVerdict(7)));
    }
}
