using WineDb.Core.Parsing;

namespace WineDb.Tests;

/// <summary>Every input here is a real value from the Wines table.</summary>
public class GrapeParserTests
{
    [Theory]
    [InlineData("Chardonnay", "Chardonnay")]
    [InlineData("Nero d'Avola", "Nero d'Avola")]
    [InlineData("Xarel-lo", "Xarel-lo")]
    [InlineData("Lambrusco di Sorbara", "Lambrusco di Sorbara")]
    public void Single_varieties_pass_through(string input, string expected)
    {
        Assert.Equal([expected], GrapeParser.Parse(input));
    }

    [Theory]
    [InlineData("Grenache / Syrah")]
    [InlineData("Grenache, Syrah")]
    [InlineData("Grenache Syrah")]
    [InlineData("Grenache/Syrah")]
    [InlineData("Grenache & Syrah")]
    [InlineData("Grenache - Syrah")]
    public void The_same_blend_written_six_ways_parses_identically(string input)
    {
        Assert.Equal(["Grenache", "Syrah"], GrapeParser.Parse(input));
    }

    [Fact]
    public void Space_separated_multiword_varieties_split_on_the_longest_match()
    {
        // The reason this needs a dictionary rather than a regex: the separator is a space, and so
        // is the gap inside "Cabernet Sauvignon".
        Assert.Equal(["Cabernet Sauvignon", "Cabernet Franc", "Merlot"],
            GrapeParser.Parse("Cabernet Sauvignon Cabernet Franc Merlot"));

        Assert.Equal(["Sauvignon Blanc", "Semillon"], GrapeParser.Parse("Sauvignon Blanc Semillon"));
    }

    [Fact]
    public void Longer_variety_names_win_over_the_bare_prefix()
    {
        Assert.Equal(["Grenache Blanc"], GrapeParser.Parse("Grenache Blanc"));
        Assert.Equal(["Grenache Gris", "Piquepoul"], GrapeParser.Parse("Grenache Gris, Piquepoul"));
        Assert.Equal(["Moscato Giallo"], GrapeParser.Parse("Moscato Giallo"));
        Assert.Equal(["Negroamaro", "Malvasia Nera"], GrapeParser.Parse("Negroamaro / Malvasia Nera"));
    }

    [Theory]
    [InlineData("Aligote", "Aligoté")]
    [InlineData("Gruner Veltliner", "Grüner Veltliner")]
    [InlineData("Albarino", "Albariño")]
    [InlineData("Mourvedre", "Mourvèdre")]
    public void Accent_variants_collapse_onto_one_spelling(string input, string expected)
    {
        Assert.Equal([expected], GrapeParser.Parse(input));
    }

    [Fact]
    public void Regional_synonyms_are_deliberately_kept_apart()
    {
        // Shiraz and Syrah are the same grape, but on this channel the name carries the style.
        Assert.Equal(["Shiraz"], GrapeParser.Parse("Shiraz"));
        Assert.Equal(["Syrah"], GrapeParser.Parse("Syrah"));
        Assert.Equal(["Pinot Gris"], GrapeParser.Parse("Pinot Gris"));
        Assert.Equal(["Pinot Grigio"], GrapeParser.Parse("Pinot Grigio"));
    }

    [Fact]
    public void A_trailing_blend_is_dropped_when_it_follows_a_variety()
    {
        Assert.Equal(["Nebbiolo"], GrapeParser.Parse("Nebbiolo Blend"));
        Assert.Equal(["Riesling"], GrapeParser.Parse("Riesling blend"));
        Assert.Equal(["Sauvignon Blanc", "Semillon"], GrapeParser.Parse("Sauvignon Blanc Semillon blend"));
    }

    [Theory]
    [InlineData("Red Blend")]
    [InlineData("White Blend")]
    [InlineData("Field Blend")]
    [InlineData("Bordeaux blend")]
    [InlineData("Rhone white blend")]
    public void Blend_labels_that_name_no_variety_are_kept_verbatim(string input)
    {
        // Better a visible "Rhone white blend" bucket than three invented varieties.
        Assert.Equal([input], GrapeParser.Parse(input));
    }

    [Fact]
    public void An_unrecognised_word_keeps_the_whole_segment_rather_than_half_parsing_it()
    {
        Assert.Equal(["Chardonnay", "Wibblegrape Noir"],
            GrapeParser.Parse("Chardonnay / Wibblegrape Noir"));
    }

    [Fact]
    public void Hyphens_split_only_when_the_hyphenated_form_is_not_itself_a_variety()
    {
        Assert.Equal(["Fiano", "Greco"], GrapeParser.Parse("Fiano-Greco"));
        Assert.Equal(["Palomino", "Pedro Ximénez"], GrapeParser.Parse("Palomino-PX"));
        Assert.Equal(["Xarel-lo"], GrapeParser.Parse("Xarel-lo"));
    }

    [Fact]
    public void Abbreviations_expand_to_every_variety_they_stand_for()
    {
        Assert.Equal(["Grenache", "Shiraz", "Mourvèdre"], GrapeParser.Parse("GSM"));
    }

    [Fact]
    public void Repeats_within_one_wine_are_collapsed_and_order_is_preserved()
    {
        Assert.Equal(["Grenache", "Shiraz", "Mourvèdre"],
            GrapeParser.Parse("GSM, Grenache"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_in_nothing_out(string? input)
    {
        Assert.Empty(GrapeParser.Parse(input));
    }
}
