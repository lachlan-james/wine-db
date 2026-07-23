using System.Text.Json;
using WineDb.Core.Extraction;
using WineDb.Core.Parsing;
using WineDb.Ingest.Extraction;

namespace WineDb.Tests;

public class NotesExtractionTests
{
    private static string Vtt(string videoId) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"{videoId}.en.vtt"));

    /// <summary>Wine 1 of the Central Otago tasting: 00:47 to 02:55 in the timestamp index.</summary>
    private static NotesPromptInput RealInput() => new(
        "2024 Prophet's Rock Pinot Gris", "Prophet's Rock", "Pinot Gris", 2024, "Central Otago",
        47, 175, VttParser.Slice(Vtt(Fixtures.CurrentFormat), 47, 175));

    [Fact]
    public void EveryObjectInTheSchemaIsClosedAndFullyRequired()
    {
        // The API rejects a schema whose objects allow extra properties or leave any property out
        // of `required`, and one bad request rejects the entire batch.
        var schema = JsonSerializer.SerializeToElement(NotesExtractionSchema.Build());

        AssertClosedObject(schema);
    }

    [Fact]
    public void SchemaUsesNoKeywordsStructuredOutputsReject()
    {
        // "For 'array' type, property 'maxItems' is not supported" — a 400 at request time, and in
        // the batch path that rejects the entire submission. The cap lives in the prompt and in
        // NotesWriter instead.
        var json = JsonSerializer.Serialize(NotesExtractionSchema.Build());

        Assert.DoesNotContain("maxItems", json);
        Assert.DoesNotContain("minItems", json);
    }

    private static void AssertClosedObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String || type.GetString() != "object")
        {
            return;
        }

        Assert.False(element.GetProperty("additionalProperties").GetBoolean());

        var properties = element.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
        var required = element.GetProperty("required").EnumerateArray().Select(r => r.GetString()!).ToHashSet();

        Assert.Equal(properties, required);

        foreach (var property in element.GetProperty("properties").EnumerateObject())
        {
            AssertClosedObject(property.Value);

            if (property.Value.TryGetProperty("items", out var items))
            {
                AssertClosedObject(items);
            }
        }
    }

    [Fact]
    public void ResultParsesTheShapeTheSchemaPins()
    {
        var result = NotesExtractor.ParseResult(
            """
            {"tasting_notes":"Pear and ginger spice.","descriptors":["pear","ginger"],
             "verdict":"Well liked.","price_aud":52,"price_basis":"revealed"}
            """);

        Assert.Equal("Pear and ginger spice.", result.TastingNotes);
        Assert.Equal(["pear", "ginger"], result.Descriptors);
        Assert.Equal("Well liked.", result.Verdict);
        Assert.Equal(52m, result.PriceAud);
        Assert.True(NotesWriter.IsRevealedPrice(result));
    }

    [Fact]
    public void NullsComeBackAsNullsNotMissingFields()
    {
        var result = NotesExtractor.ParseResult(
            """
            {"tasting_notes":null,"descriptors":[],"verdict":null,"price_aud":null,"price_basis":"none"}
            """);

        Assert.Null(result.TastingNotes);
        Assert.Empty(result.Descriptors);
        Assert.False(NotesWriter.IsRevealedPrice(result));
    }

    [Fact]
    public void PromptCarriesTheWineIdentityAndTheSlicedTranscript()
    {
        var prompt = NotesExtractionPrompt.BuildUserContent(RealInput());

        // Identity comes from the description and is the reliable half of the prompt — without it
        // the model re-identifies the wine from mangled captions.
        Assert.Contains("label: 2024 Prophet's Rock Pinot Gris", prompt);
        Assert.Contains("grape: Pinot Gris", prompt);
        Assert.Contains("region: Central Otago", prompt);
        Assert.Contains("from_seconds=\"47\" to_seconds=\"175\"", prompt);
    }

    [Fact]
    public void PromptOmitsIdentityFieldsThatArentKnown()
    {
        var prompt = NotesExtractionPrompt.BuildUserContent(
            new NotesPromptInput("Unico Zelo Esoterico", null, null, null, null, 60, 240, "some talk"));

        Assert.Contains("label: Unico Zelo Esoterico", prompt);
        Assert.DoesNotContain("producer:", prompt);
        Assert.DoesNotContain("vintage:", prompt);
    }

    [Fact]
    public void ASlicedSegmentCarriesOnlyItsOwnWine()
    {
        // The whole point of pass 2 slicing: one wine's segment, not the full transcript. The
        // fixture VTT covers the first few minutes only, so this checks the boundaries rather than
        // the size ratio.
        var full = VttParser.Slice(Vtt(Fixtures.CurrentFormat), 0, int.MaxValue);
        var slice = RealInput().TranscriptSlice;

        Assert.NotEmpty(slice);
        Assert.True(slice.Length < full.Length, $"slice {slice.Length} vs full {full.Length}");

        // The intro, before wine 1 is poured at 00:47.
        Assert.Contains("blind tasting wine is", full);
        Assert.DoesNotContain("blind tasting wine is", slice);
    }

    [Fact]
    public void CustomIdsRoundTripAndSatisfyTheApiPattern()
    {
        var customId = NotesExtractor.CustomId(1377);

        Assert.True(BatchCustomId.IsAcceptable(customId));
        Assert.Equal(1377, NotesExtractor.WineIdFromCustomId(customId));

        // A pass 1 id must never be read as a wine id, or results land on the wrong row.
        Assert.Null(NotesExtractor.WineIdFromCustomId(BatchCustomId.ForDescription("7DNwPf5gvtw")));
    }
}
