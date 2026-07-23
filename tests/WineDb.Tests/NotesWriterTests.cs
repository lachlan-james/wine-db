using System.Text.Json;
using WineDb.Core.Entities;
using WineDb.Core.Extraction;

namespace WineDb.Tests;

public class NotesWriterTests
{
    private static readonly DateTime Now = new(2026, 7, 23, 10, 0, 0, DateTimeKind.Utc);

    private static Wine NewWine() => new()
    {
        VideoId = "7DNwPf5gvtw",
        RawLabel = "2024 Prophet's Rock Pinot Gris",
        NormalizedKey = "prophet's rock|2024|pinot gris"
    };

    [Fact]
    public void WritesNotesDescriptorsAndVerdict()
    {
        var wine = NewWine();

        NotesWriter.Apply(wine, new NotesExtractionResult
        {
            TastingNotes = "  Stone fruit and ginger, with a long dry finish.  ",
            Descriptors = ["Stone fruit", "ginger", "  ", "dry"],
            Verdict = "A favourite of the table.",
            PriceBasis = "none"
        }, Now);

        Assert.Equal("Stone fruit and ginger, with a long dry finish.", wine.TastingNotes);
        Assert.Equal("A favourite of the table.", wine.Verdict);
        Assert.Equal(Now, wine.NotesExtractedAt);
        Assert.Equal(
            ["stone fruit", "ginger", "dry"],
            JsonSerializer.Deserialize<string[]>(wine.Descriptors!)!);
    }

    [Fact]
    public void StampsNotesExtractedAtEvenWhenTheSegmentSaidNothing()
    {
        var wine = NewWine();

        // Otherwise a segment with nothing in it stays in the work set and is paid for on every run.
        NotesWriter.Apply(wine, new NotesExtractionResult { PriceBasis = "none" }, Now);

        Assert.Null(wine.TastingNotes);
        Assert.Null(wine.Descriptors);
        Assert.Equal(Now, wine.NotesExtractedAt);
    }

    [Fact]
    public void RevealedPriceUpgradesConfidenceToStated()
    {
        var wine = NewWine();
        wine.PriceAud = 40m;
        wine.PriceConfidence = PriceConfidence.Inferred;

        NotesWriter.Apply(wine, new NotesExtractionResult
        {
            PriceAud = 52m,
            PriceBasis = "revealed"
        }, Now);

        Assert.Equal(52m, wine.PriceAud);
        Assert.Equal(PriceConfidence.Stated, wine.PriceConfidence);
    }

    [Theory]
    [InlineData("guess", 38)]
    [InlineData("none", 38)]
    [InlineData("revealed", null)]
    [InlineData("revealed", 0)]
    [InlineData("revealed", 9999)]
    public void GuessedImplausibleOrMissingPricesAreIgnored(string basis, int? price)
    {
        // The whole format is people guessing prices out loud — a guess is not evidence, and
        // letting one through would overwrite a real price from the description.
        var wine = NewWine();
        wine.PriceAud = 40m;
        wine.PriceConfidence = PriceConfidence.Inferred;

        NotesWriter.Apply(wine, new NotesExtractionResult
        {
            PriceAud = price,
            PriceBasis = basis
        }, Now);

        Assert.Equal(40m, wine.PriceAud);
        Assert.Equal(PriceConfidence.Inferred, wine.PriceConfidence);
    }

    [Fact]
    public void DescriptorsAreCappedAtTheSchemaLimit()
    {
        var wine = NewWine();
        var many = Enumerable.Range(1, 20).Select(i => $"descriptor {i}").ToList();

        NotesWriter.Apply(wine, new NotesExtractionResult { Descriptors = many, PriceBasis = "none" }, Now);

        Assert.Equal(
            NotesExtractionSchema.MaxDescriptors,
            JsonSerializer.Deserialize<string[]>(wine.Descriptors!)!.Length);
    }
}
