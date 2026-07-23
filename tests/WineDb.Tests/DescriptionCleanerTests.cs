using WineDb.Core.Parsing;

namespace WineDb.Tests;

public class DescriptionCleanerTests
{
    [Theory]
    [InlineData(Fixtures.CurrentFormat)]
    [InlineData(Fixtures.OlderFormat)]
    [InlineData(Fixtures.OldestFormat)]
    [InlineData(Fixtures.NoWines)]
    public void StripsAffiliateAndSocialBoilerplate(string videoId)
    {
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(videoId));

        Assert.DoesNotContain("geni.us", cleaned);
        Assert.DoesNotContain("ko-fi.com", cleaned);
        Assert.DoesNotContain("buymeacoffee.com", cleaned);
        Assert.DoesNotContain("discord.gg", cleaned);
        Assert.DoesNotContain("instagram.com", cleaned);
        Assert.DoesNotContain("differentdrop.com/collections", cleaned);
        Assert.DoesNotContain("Hit That Subscribe", cleaned);
    }

    [Fact]
    public void KeepsProductUrls_TheyEncodeVintageProducerAndGrape()
    {
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.CurrentFormat));

        Assert.Contains("BUY THE WINES:", cleaned);
        Assert.Contains("differentdrop.com/products/2024-prophets-rock-pinot-gris", cleaned);
        Assert.Contains("differentdrop.com/products/2022-la-ferme-de-sato-sous-bois-cabernet-franc", cleaned);
    }

    [Fact]
    public void KeepsTheTimestampIndex()
    {
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.CurrentFormat));

        Assert.Contains("00:47 - 2024 Prophet's Rock Pinot Gris", cleaned);
        Assert.Contains("10:42 - Group Chat!", cleaned);
    }

    [Fact]
    public void StripsHashtagWall_ButKeepsTheLineItIsAppendedTo()
    {
        // The oldest format appends 30+ tags inline to the last wine's line.
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.OldestFormat));

        Assert.DoesNotContain("#barolo", cleaned);
        Assert.DoesNotContain("#winetasting", cleaned);
        Assert.Contains("Latta Vino", cleaned);
        Assert.Contains("bit.ly/31xsSUC", cleaned);
    }

    [Fact]
    public void KeepsWineNumbering_WhichLooksLikeAHashtag()
    {
        Assert.Contains("Wine #1 - ", DescriptionCleaner.Clean(Fixtures.Description(Fixtures.CurrentFormat)));
        Assert.Contains("#1 -", DescriptionCleaner.Clean(Fixtures.Description(Fixtures.OlderFormat)));
    }

    [Fact]
    public void RemovesInlineBoilerplate_ButKeepsRealProseOnTheSameLine()
    {
        // The oldest format runs the ko-fi and buymeacoffee plugs into the same line as the blurb.
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.OldestFormat));

        Assert.DoesNotContain("We're Thirsty", cleaned);
        Assert.Contains("Access These Wines Direct From The Winemaker's Themselves!", cleaned);
    }

    [Fact]
    public void StripsMailingAddress_BothHeadingVariants()
    {
        var current = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.CurrentFormat));
        Assert.DoesNotContain("Want To Send In Some Wine For Review", current);
        Assert.DoesNotContain("24 Victoria St", current);

        var older = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.OlderFormat));
        Assert.DoesNotContain("WANNA SEND US STUFF", older);
        Assert.DoesNotContain("5 Adelaide Terrace", older);
        // ...without taking the wine lineup that precedes it.
        Assert.Contains("2019 Benjamin Leroux (Burgundy) Chardonnay", older);
    }

    [Fact]
    public void ReducesAnAllBoilerplateShortToAlmostNothing()
    {
        // 4FkNTjzFuhQ's description is boilerplate end to end — no blurb, no wines. Collapsing it
        // to a few bytes is the point: roughly half the catalogue looks like this, and classifying
        // those as NoWines should cost almost no input tokens.
        var raw = Fixtures.Description(Fixtures.NoWines);
        var cleaned = DescriptionCleaner.Clean(raw);

        Assert.True(raw.Length > 1000);
        Assert.True(cleaned.Length < 50, $"expected near-empty, got {cleaned.Length} chars: {cleaned}");
    }

    [Fact]
    public void DoesNotLeaveLinesIndentedAfterRemovingAnInlinePlug()
    {
        var cleaned = DescriptionCleaner.Clean(Fixtures.Description(Fixtures.OldestFormat));

        Assert.All(cleaned.Split('\n'), line => Assert.Equal(line.TrimStart(), line));
    }

    [Fact]
    public void CutsRoughlyFortyPercentOfTheCurrentFormat()
    {
        var raw = Fixtures.Description(Fixtures.CurrentFormat);
        var cleaned = DescriptionCleaner.Clean(raw);

        var saved = 1.0 - ((double)cleaned.Length / raw.Length);
        Assert.InRange(saved, 0.30, 0.60);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  \n ")]
    public void HandlesEmptyInput(string? description) =>
        Assert.Equal(string.Empty, DescriptionCleaner.Clean(description));
}
