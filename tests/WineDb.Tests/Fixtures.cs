namespace WineDb.Tests;

/// <summary>Descriptions saved verbatim from the four real shapes found on the channel.
/// See docs/RESEARCH.md for what each one covers.</summary>
public static class Fixtures
{
    /// <summary>Current format: BUY THE WINES: / TIMESTAMPS, 6 wines, full timestamps.</summary>
    public const string CurrentFormat = "7DNwPf5gvtw";

    /// <summary>Older format: Links to Wine: / Timestamps:, 3 wines.</summary>
    public const string OlderFormat = "e5TwXrvacjs";

    /// <summary>Oldest format: bare "Name - bit.ly/xxx" lines, 6 wines, no timestamps at all.</summary>
    public const string OldestFormat = "M-Uf6ROLusg";

    /// <summary>A short with no wine lineup.</summary>
    public const string NoWines = "4FkNTjzFuhQ";

    public static string Description(string videoId) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"{videoId}.description.txt"));
}
