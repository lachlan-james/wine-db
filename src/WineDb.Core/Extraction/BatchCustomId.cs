using System.Text.RegularExpressions;

namespace WineDb.Core.Extraction;

/// <summary>Batch API results come back in any order, so every request is keyed by custom_id and
/// matched on the way out — never by position.
///
/// The API enforces <c>^[a-zA-Z0-9_-]{1,64}$</c> and rejects the whole batch if any id fails it.
/// That rules out the obvious "desc:{id}" separator. YouTube ids contain hyphens and underscores
/// themselves, so ids are read back by stripping the prefix, not by splitting.</summary>
public static partial class BatchCustomId
{
    public const string DescriptionPrefix = "desc-";
    public const string NotesPrefix = "notes-";
    public const string VerdictPrefix = "score-";

    public static string ForDescription(string videoId) => DescriptionPrefix + videoId;

    public static string ForNotes(int wineId) => NotesPrefix + wineId;

    public static string ForVerdict(int wineId) => VerdictPrefix + wineId;

    public static string? VideoIdFrom(string customId) => StripPrefix(customId, DescriptionPrefix);

    public static int? WineIdFrom(string customId) =>
        int.TryParse(StripPrefix(customId, NotesPrefix), out var id) ? id : null;

    public static int? WineIdFromVerdict(string customId) =>
        int.TryParse(StripPrefix(customId, VerdictPrefix), out var id) ? id : null;

    /// <summary>The pattern the API enforces. Exposed so tests can assert against the real rule
    /// rather than a paraphrase of it.</summary>
    public static bool IsAcceptable(string customId) => AcceptableRegex().IsMatch(customId);

    private static string? StripPrefix(string customId, string prefix) =>
        customId.StartsWith(prefix, StringComparison.Ordinal) ? customId[prefix.Length..] : null;

    [GeneratedRegex(@"^[a-zA-Z0-9_-]{1,64}$")]
    private static partial Regex AcceptableRegex();
}
