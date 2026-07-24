using System.Globalization;
using System.Text;

namespace WineDb.Core.Parsing;

/// <summary>Splits a free-text grape string into its component varieties.
///
/// Pass 1 wrote whatever the description said, so a blend arrives in a dozen shapes —
/// "Grenache / Syrah", "Cinsault Grenache", "Cabernet Sauvignon, Shiraz, Merlot", "GSM",
/// "Nebbiolo Blend". That turned 1,389 wines into 239 facet values, most of them one row deep.
/// Splitting on a known-variety dictionary collapses those to the varieties actually in the bottle,
/// so filtering on Grenache finds the GSM too.
///
/// Deliberately does <em>not</em> merge regional synonyms: Shiraz and Syrah stay apart, as do Pinot
/// Gris and Pinot Grigio, because on this channel the distinction is the point. Accent and spelling
/// variants of the <em>same</em> name do merge ("Aligote" -> "Aligoté").</summary>
public static class GrapeParser
{
    /// <summary>Canonical display spellings. Everything here is matched accent- and case-folded, so
    /// only one spelling of each name is needed; aliases that are a different <em>word</em> go in
    /// <see cref="Aliases"/>.</summary>
    private static readonly string[] Varieties =
    [
        "Aglianico", "Albanello", "Albariño", "Aligoté", "Alvarinho", "Areni Noir", "Arinto", "Arneis",
        "Assyrtiko", "Barbera", "Blaufränkisch", "Bonarda", "Braucol", "Cabernet Franc",
        "Cabernet Sauvignon", "Carignan", "Carmenere", "Carricante", "Catarratto", "Cereza",
        "Chambourcin", "Chardonnay", "Chenin Blanc", "Cinsault", "Cortese", "Corvina", "Croatina",
        "Dolcetto", "Dornfelder", "Durif", "Encruzado", "Falanghina", "Fiano", "Flora", "Frappato",
        "Friulano", "Frontignac", "Furmint", "Gamay", "Garganega", "Garnacha", "Garnatxa Blanca",
        "Gewürztraminer", "Graciano", "Grauburgunder", "Greco", "Grenache", "Grenache Blanc",
        "Grenache Gris", "Grillo", "Grolleau", "Gros Manseng", "Grüner Veltliner", "Hondarrabi Zuri",
        "Inzolia", "Kerner", "Khikhvi", "Koshu", "Lagrein", "Lambrusco di Sorbara", "Lambrusco Maestri",
        "Macabeo", "Malbec", "Malvasia", "Malvasia Nera", "Mammolo", "Manzoni Bianco", "Marsanne",
        "Marselan", "Mataro", "Maturana Tinta", "Melon de Bourgogne", "Mencia", "Merlot", "Monastrell",
        "Montepulciano", "Moscato", "Moscato Giallo", "Moschofilero", "Mourvèdre", "Muscat",
        "Muscat de Hamburg", "Nebbiolo", "Negroamaro", "Nerello Cappuccio", "Nerello Mascalese",
        "Nero d'Avola", "Nosiola", "Ortega", "Pais", "Palomino", "Passerina", "Pecorino",
        "Pedro Ximénez", "Petit Manseng", "Petit Verdot", "Picolit", "Picpoul", "Pigato", "Pinot Blanc",
        "Pinot Grigio", "Pinot Gris", "Pinot Meunier", "Pinot Noir", "Pinotage", "Piquepoul",
        "Poulsard", "Primitivo", "Prosecco", "Refosco", "Ribolla Gialla", "Riesling", "Rkatsiteli",
        "Robola", "Roussanne", "Sangiovese", "Saperavi", "Sauvignon Blanc", "Savagnin", "Savatiano",
        "Scheurebe", "Sciacarello", "Semillon", "Shiraz", "Spätburgunder", "Syrah", "Tannat",
        "Tarrango", "Tempranillo", "Teroldego", "Terrano", "Tibouren", "Timorasso", "Tinta Barocca",
        "Tinta Cao", "Tinto Fino", "Tocai Friulano", "Touriga", "Trebbiano", "Trebbiano di Soave",
        "Trousseau", "Verdelho", "Verdicchio", "Vermentino", "Viognier", "Weissburgunder",
        "Welschriesling", "Xarel-lo", "Xinomavro", "Zibibbo", "Zinfandel", "Zweigelt",
    ];

    /// <summary>Written one way in the data, canonically another. Only same-grape renamings and
    /// bare shorthands — never a regional synonym that carries meaning of its own.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["cabernet"] = "Cabernet Sauvignon",   // Australian shorthand: "Cabernet Merlot"
        ["sauvignon"] = "Sauvignon Blanc",     // "Chardonnay Sauvignon"
        ["tocai"] = "Tocai Friulano",
        ["melon blanc"] = "Melon de Bourgogne",
        ["px"] = "Pedro Ximénez",
    };

    /// <summary>Abbreviations that stand for several varieties at once.</summary>
    private static readonly Dictionary<string, string[]> Abbreviations = new(StringComparer.Ordinal)
    {
        ["gsm"] = ["Grenache", "Shiraz", "Mourvèdre"],
    };

    private static readonly Dictionary<string, string> Lookup = BuildLookup();
    private static readonly int LongestPhrase = 3;

    /// <summary>Splits <paramref name="grape"/> into canonical varieties, in the order written.
    ///
    /// A segment that cannot be fully resolved is returned verbatim rather than half-parsed, so
    /// "Rhone red blend" and anything the dictionary has never seen survive intact and stay visible
    /// in the facet list instead of silently becoming a wrong variety.</summary>
    public static IReadOnlyList<string> Parse(string? grape)
    {
        if (string.IsNullOrWhiteSpace(grape)) return [];

        var result = new List<string>();

        foreach (var segment in Split(grape))
        {
            foreach (var variety in ParseSegment(segment))
            {
                if (!result.Contains(variety, StringComparer.Ordinal))
                {
                    result.Add(variety);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> Split(string grape) =>
        grape.Split(['/', ',', '&', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(part => part.Split(" - ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(part => part.Length > 0);

    private static List<string> ParseSegment(string segment)
    {
        // "Nebbiolo Blend" is Nebbiolo; "Red Blend" is not a variety at all and falls through to
        // being kept verbatim below.
        var trimmed = StripTrailingBlend(segment);
        var words = Tokenize(trimmed);

        if (words.Count == 0) return [segment];

        var matched = new List<string>();

        for (var i = 0; i < words.Count;)
        {
            var take = Math.Min(LongestPhrase, words.Count - i);
            var hit = false;

            // Longest phrase first, so "Grenache Blanc" never resolves as bare Grenache.
            for (; take > 0; take--)
            {
                var phrase = string.Join(' ', words.GetRange(i, take));
                if (Abbreviations.TryGetValue(phrase, out var many))
                {
                    matched.AddRange(many);
                    hit = true;
                    break;
                }

                if (Lookup.TryGetValue(phrase, out var one))
                {
                    matched.Add(one);
                    hit = true;
                    break;
                }
            }

            // One unrecognised word makes the whole segment untrustworthy — keep it as written.
            if (!hit) return [segment];

            i += take;
        }

        return matched;
    }

    private static string StripTrailingBlend(string segment) =>
        segment.EndsWith(" blend", StringComparison.OrdinalIgnoreCase)
            ? segment[..^" blend".Length].TrimEnd()
            : segment;

    /// <summary>Fold to the matching form: lowercase, accents stripped. Hyphens become word breaks
    /// unless the hyphenated word is itself a variety ("Xarel-lo" stays, "Fiano-Greco" splits).</summary>
    private static List<string> Tokenize(string segment)
    {
        var words = new List<string>();

        foreach (var raw in segment.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var word = Fold(raw);
            if (word.Length == 0) continue;

            if (word.Contains('-') && !Lookup.ContainsKey(word))
            {
                words.AddRange(word.Split('-', StringSplitOptions.RemoveEmptyEntries));
            }
            else
            {
                words.Add(word);
            }
        }

        return words;
    }

    private static string Fold(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);

        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c) || c is '\'' or '-') sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }

    private static Dictionary<string, string> BuildLookup()
    {
        var lookup = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var variety in Varieties)
        {
            lookup[FoldPhrase(variety)] = variety;
        }

        foreach (var (alias, canonical) in Aliases)
        {
            lookup[alias] = canonical;
        }

        return lookup;
    }

    private static string FoldPhrase(string phrase) =>
        string.Join(' ', phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Fold));
}
