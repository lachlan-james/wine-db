using WineDb.Core.Extraction;
using WineDb.Core.Parsing;

namespace WineDb.Tests;

public class WineLabelTests
{
    [Theory]
    [InlineData("Wine #1: 2022 Kir Yianni Assyrtiko", "2022 Kir Yianni Assyrtiko")]
    [InlineData("Wine #1 - 2024 Grosset Polish Hill Riesling", "2024 Grosset Polish Hill Riesling")]
    [InlineData("#1 -  2020 Turon (Adelaide Hills) Chardonnay", "2020 Turon (Adelaide Hills) Chardonnay")]
    [InlineData("Wine 3 - 2019 Something", "2019 Something")]
    public void StripsLineupNumbering(string raw, string expected) =>
        Assert.Equal(expected, WineLabel.Tidy(raw));

    [Theory]
    [InlineData("2022 Domaine la Remejeanne Cotes du Rhone")]
    [InlineData("2018 Cirillo 1850 Ancestor Vine Grenache")]
    [InlineData("1998 Penfolds Grange")]
    public void DoesNotEatTheVintage(string label) => Assert.Equal(label, WineLabel.Tidy(label));

    [Fact]
    public void StripsUrls() =>
        Assert.Equal("Latta Vino",
            WineLabel.Tidy("Latta Vino - http://bit.ly/31xsSUC"));

    [Fact]
    public void PrefersTheTimestampIndexLabelOverAUrl()
    {
        List<TimestampEntry> entries =
        [
            new(0, "Introduction!"),
            new(35, "Wine #1: 2022 Kir Yianni Assyrtiko Amyndeon PGI")
        ];

        var resolved = WineLabel.Resolve(
            "Wine #1 - https://www.differentdrop.com/products/2022-kir-yianni-assyrtiko-amyndeon",
            35, entries);

        Assert.Equal("2022 Kir Yianni Assyrtiko Amyndeon PGI", resolved);
    }

    [Fact]
    public void PrefersTheModelLabelWhenItIsUsable()
    {
        // The index and the BUY THE WINES line sometimes disagree on a vintage. The model's label
        // agrees with the Vintage column, so it wins whenever it survives tidying.
        List<TimestampEntry> entries = [new(35, "Wine #5: 2020 Produttori del Barbaresco Riserva Rabaja")];

        Assert.Equal("2021 Produttori del Barbaresco Riserva Rabaja",
            WineLabel.Resolve("Wine #5 - 2021 Produttori del Barbaresco Riserva Rabaja", 35, entries));
    }

    [Fact]
    public void KeepsTheModelLabelWhenTheIndexHasNoMatch()
    {
        List<TimestampEntry> entries = [new(0, "Introduction!")];

        Assert.Equal("2024 Prophet's Rock Pinot Gris",
            WineLabel.Resolve("2024 Prophet's Rock Pinot Gris", 999, entries));
    }

    [Fact]
    public void KeepsTheModelLabelWhenThereIsNoTimestampAtAll() =>
        Assert.Equal("Unico Zelo Esoterico", WineLabel.Resolve("Unico Zelo Esoterico", null, []));

    [Fact]
    public void ComposesFromFieldsWhenNothingElseIsUsable() =>
        Assert.Equal("2022 Kir Yianni Assyrtiko",
            WineLabel.Compose(2022, "Kir Yianni", "Assyrtiko", "fallback"));

    [Fact]
    public void ComposeFallsBackWhenEveryFieldIsMissing() =>
        Assert.Equal("fallback", WineLabel.Compose(null, null, null, "fallback"));

    [Theory]
    [InlineData("Wine #1 - https://example.com/x", true)]
    [InlineData("2022 Kir Yianni Assyrtiko", false)]
    public void DetectsUrlLabels(string label, bool expected) =>
        Assert.Equal(expected, WineLabel.LooksLikeUrl(label));

    [Fact]
    public void RealFixtureLabelsAreLeftAlone()
    {
        // The current-format index already carries clean names; relabelling must be a no-op there.
        var entries = TimestampIndex.Parse(
            DescriptionCleaner.Clean(Fixtures.Description(Fixtures.CurrentFormat)));

        Assert.Equal("2024 Prophet's Rock Pinot Gris",
            WineLabel.Resolve("2024 Prophet's Rock Pinot Gris", 47, entries));
    }
}
