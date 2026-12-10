using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Parser de dates FR : numériques (28/10/2024, 2024-10-28…) et textuelles (28 Octo 2024…),
/// avec normalisation des confusions OCR chiffres/lettres (O→0 dans les tokens numériques)
/// et mois reconnus en fuzzy borné (similarité ≥ 0.75, vainqueur unique par mois,
/// exact exigé pour les tokens de 3 lettres). Une date n'est retournée que si
/// jour/mois/année composent une date calendaire réelle.
/// </summary>
public sealed partial class FrenchDateParser : IFrenchDateParser
{
    private static readonly Dictionary<string, int> MonthKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["janv"] = 1, ["janvier"] = 1,
        ["fevr"] = 2, ["fevrier"] = 2,
        ["mars"] = 3,
        ["avr"] = 4, ["avril"] = 4,
        ["mai"] = 5,
        ["juin"] = 6,
        ["juil"] = 7, ["juillet"] = 7,
        ["aout"] = 8,
        ["sept"] = 9, ["septembre"] = 9,
        ["oct"] = 10, ["octo"] = 10, ["octobre"] = 10,
        ["nov"] = 11, ["novembre"] = 11,
        ["dec"] = 12, ["decembre"] = 12,
    };

    public bool TryParse(string? text, out FrenchDateParseResult? result)
    {
        var all = FindAll(text);
        result = all.FirstOrDefault();
        return result is not null;
    }

    public IReadOnlyList<FrenchDateParseResult> FindAll(string? text)
    {
        var results = new List<FrenchDateParseResult>();
        if (string.IsNullOrWhiteSpace(text)) return results;
        var normalized = NormalizeDigitTokens(text);

        foreach (Match m in YmdRegex().Matches(normalized))
        {
            if (TryCreate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), out var d))
                Add(results, d, m.Value, 0.95, isTextual: false);
        }
        foreach (Match m in DmyRegex().Matches(normalized))
        {
            var y = int.Parse(m.Groups[3].Value);
            if (y < 100) y += y <= 49 ? 2000 : 1900;
            if (TryCreate(y, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value), out var d))
                Add(results, d, m.Value, 0.95, isTextual: false);
        }
        foreach (Match m in TextualRegex().Matches(normalized))
        {
            if (!IsMonthToken(m.Groups[2].Value, out var month, out var similarity)) continue;
            if (!TryCreate(int.Parse(m.Groups[3].Value), month, int.Parse(m.Groups[1].Value), out var d)) continue;
            Add(results, d, m.Value, 0.5 + 0.4 * similarity, isTextual: true);
        }
        return results.OrderByDescending(r => r.Confidence).ToList();
    }

    public bool TryParsePartial(string? text, out PartialFrenchDateParseResult? result)
    {
        var all = FindPartials(text);
        result = all.FirstOrDefault();
        return result is not null;
    }

    /// <summary>
    /// Dates partielles mois + année : le jour peut être absent, tronqué ou mal lu
    /// (« Octo 2024 », « 10/2024 », « 2024 Octobre ») tant que le mois (token non ambigu)
    /// et une année complète à 4 chiffres sont présents. « Octo 204 » (année tronquée)
    /// est rejeté : on ne devine pas le dernier chiffre.
    /// </summary>
    public IReadOnlyList<PartialFrenchDateParseResult> FindPartials(string? text)
    {
        var results = new List<PartialFrenchDateParseResult>();
        if (string.IsNullOrWhiteSpace(text)) return results;
        var normalized = NormalizeDigitTokens(text);

        foreach (Match m in PartialTextualRegex().Matches(normalized))
        {
            if (!IsMonthToken(m.Groups["mon"].Value, out var month, out var similarity)) continue;
            var year = int.Parse(m.Groups["y"].Value);
            if (!IsValidYear(year)) continue;
            AddPartial(results, month, year, m.Value, 0.45 + 0.35 * similarity, isTextual: true);
        }
        foreach (Match m in PartialTextualReverseRegex().Matches(normalized))
        {
            if (!IsMonthToken(m.Groups["mon"].Value, out var month, out var similarity)) continue;
            var year = int.Parse(m.Groups["y"].Value);
            if (!IsValidYear(year)) continue;
            AddPartial(results, month, year, m.Value, 0.45 + 0.35 * similarity, isTextual: true);
        }
        foreach (Match m in PartialNumericMyRegex().Matches(normalized))
        {
            var month = int.Parse(m.Groups["mo"].Value);
            var year = int.Parse(m.Groups["y"].Value);
            if (month is < 1 or > 12 || !IsValidYear(year)) continue;
            AddPartial(results, month, year, m.Value, 0.85, isTextual: false);
        }
        foreach (Match m in PartialNumericYmRegex().Matches(normalized))
        {
            var year = int.Parse(m.Groups["y"].Value);
            var month = int.Parse(m.Groups["mo"].Value);
            if (month is < 1 or > 12 || !IsValidYear(year)) continue;
            AddPartial(results, month, year, m.Value, 0.85, isTextual: false);
        }
        return results.OrderByDescending(r => r.Confidence).ToList();
    }

    private static void AddPartial(List<PartialFrenchDateParseResult> list, int month, int year, string raw, double confidence, bool isTextual)
    {
        var clean = Regex.Replace(raw, @"\s+", " ").Trim();
        if (!list.Any(r => r.Month == month && r.Year == year && r.RawMatch == clean))
            list.Add(new PartialFrenchDateParseResult
            {
                Month = month, Year = year, RawMatch = clean,
                Confidence = confidence, IsTextualMonth = isTextual,
            });
    }

    private static bool IsValidYear(int year) => year >= 1900 && year <= DateTime.Now.Year + 1;

    public bool IsMonthToken(string? token, out int month, out double similarity)
    {
        month = 0;
        similarity = 0;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var normalized = NormalizeMonthToken(token);
        if (normalized.Length < 3) return false;

        // Variante de comparaison : l'OCR confond souvent 'o' et 'u' (« Octü » / « Octu »
        // pour « Octo »). On garde toujours la meilleure des deux lectures.
        var ouVariant = normalized.Replace('u', 'o');
        var bestByMonth = new Dictionary<int, double>();
        foreach (var (key, m) in MonthKeys)
        {
            var sim = Math.Max(CharSimilarity(normalized, key), CharSimilarity(ouVariant, key));
            if (!bestByMonth.TryGetValue(m, out var cur) || sim > cur) bestByMonth[m] = sim;
        }
        var ordered = bestByMonth.OrderByDescending(kv => kv.Value).ToList();
        var best = ordered[0];
        var second = ordered.Count > 1 ? ordered[1].Value : 0;
        var threshold = normalized.Length <= 3 ? 0.99 : 0.75;
        if (best.Value < threshold || best.Value - second < 0.10) return false;
        month = best.Key;
        similarity = best.Value;
        return true;
    }

    /// <summary>Minuscules, sans accents, '0'->'o' (confusion OCR Oct0/0ctobre), ponctuation retirée.</summary>
    internal static string NormalizeMonthToken(string token)
    {
        var decomposed = token.Trim().Trim('.').Normalize(NormalizationForm.FormD).ToLowerInvariant();
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch == '0' ? 'o' : ch);
        }
        return sb.ToString();
    }

    /// <summary>Dans les tokens contenant des chiffres, O/o->0 et l/I/|->1 (ex. « 2O24 », « 28/1O/2024 »).</summary>
    internal static string NormalizeDigitTokens(string text)
    {
        return TokenRegex().Replace(text, match =>
        {
            var token = match.Value;
            if (!token.Any(char.IsDigit)) return token;
            if (!token.All(c => char.IsDigit(c) || c is '/' or '-' or '.' or 'O' or 'o' or 'l' or 'I' or '|')) return token;
            var sb = new StringBuilder(token.Length);
            foreach (var ch in token)
                sb.Append(ch is 'O' or 'o' ? '0' : ch is 'l' or 'I' or '|' ? '1' : ch);
            return sb.ToString();
        });
    }

    private static void Add(List<FrenchDateParseResult> list, DateOnly date, string raw, double confidence, bool isTextual)
    {
        var clean = Regex.Replace(raw, @"\s+", " ").Trim();
        if (!list.Any(r => r.Date == date && r.RawMatch == clean))
            list.Add(new FrenchDateParseResult { Date = date, RawMatch = clean, Confidence = confidence, IsTextualMonth = isTextual });
    }

    private static bool TryCreate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year < 1900 || year > DateTime.Now.Year + 1) return false;
        try { date = new DateOnly(year, month, day); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    private static double CharSimilarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return 1.0 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }

    [GeneratedRegex(@"[A-Za-zÀ-ÖØ-öø-ÿ0-9]+(?:[/.\-][A-Za-zÀ-ÖØ-öø-ÿ0-9]+)*")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})[/.\-](?<mo>\d{1,2})[/.\-](?<d>\d{1,2})(?!\d)")]
    private static partial Regex YmdRegex();

    [GeneratedRegex(@"(?<!\d)(?<d>\d{1,2})[/.\-](?<mo>\d{1,2})[/.\-](?<y>\d{4}|\d{2})(?!\d)")]
    private static partial Regex DmyRegex();

    // Mois textuel : le token peut contenir des chiffres lus à la place de lettres (0ct0bre).
    [GeneratedRegex(@"(?<!\d)(?<d>\d{1,2})\s*[/.\-:]?\s*(?<mon>[A-Za-zÀ-öø-ÿ0-9]{3,14})\.?\s*[/.\-:]?\s*(?<y>\d{4})(?!\d)")]
    private static partial Regex TextualRegex();

    // Partiels mois+année (jour illisible) : mois textuel puis année, ou année puis mois.
    [GeneratedRegex(@"(?<!\d)(?<mon>[A-Za-zÀ-öø-ÿ0-9]{3,14})\.?\s*[/.\-:]?\s*(?<y>\d{4})(?!\d)")]
    private static partial Regex PartialTextualRegex();

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})\s*[/.\-]?\s*(?<mon>[A-Za-zÀ-öø-ÿ0-9]{3,14})(?!\d)")]
    private static partial Regex PartialTextualReverseRegex();

    [GeneratedRegex(@"(?<!\d)(?<mo>\d{1,2})[/.\-](?<y>\d{4})(?!\d)")]
    private static partial Regex PartialNumericMyRegex();

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})[/.\-](?<mo>\d{1,2})(?!\d)")]
    private static partial Regex PartialNumericYmRegex();
}
