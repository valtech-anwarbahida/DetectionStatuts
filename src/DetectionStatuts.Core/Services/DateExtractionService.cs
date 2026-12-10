using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Extraction de date depuis le texte OCR d'UN crop de tampon (jamais depuis le document entier).
/// Formats : dd/MM/yyyy, dd-MM-yyyy, dd.mm.yyyy, yyyy/MM/dd, dd MMM yyyy (FR/AR, mois abrégés inclus),
/// chiffres arabes orientaux/persans normalisés. Échec ou désaccord net => Found=false :
/// l'appelant bascule en revue manuelle, aucune date n'est inventée.
/// </summary>
public sealed partial class DateExtractionService : IDateExtractionService
{
    private readonly IArabicTextNormalizationService _arabic;
    private readonly ITextNormalizationService _textNorm;
    private readonly Dictionary<string, int> _monthNames;

    public DateExtractionService(IArabicTextNormalizationService arabic, ITextNormalizationService textNorm)
    {
        _arabic = arabic;
        _textNorm = textNorm;
        _monthNames = BuildMonthMap();
    }

    private sealed record RawCandidate(DateOnly Date, string Raw);

    public DateExtractionResult Extract(string? ocrText)
        => ExtractFromTexts(new[]
        {
            new OcrResult { Text = ocrText ?? string.Empty, MeanConfidence = 0.85, Language = string.Empty },
        });

    public DateExtractionResult ExtractFromTexts(IReadOnlyList<OcrResult> ocrResults)
    {
        var allText = string.Join("\n", ocrResults.Select(r => r.Text));
        if (ocrResults.Count == 0 || string.IsNullOrWhiteSpace(allText))
            return Fail(allText);

        var perResult = ocrResults.Select(r => (Result: r, Dates: FindCandidates(r.Text))).ToList();
        var groups = perResult
            .Where(x => x.Dates.Count > 0)
            .SelectMany(x => x.Dates.Select(d => (Date: d.Date, Raw: d.Raw, Conf: x.Result.MeanConfidence)))
            .GroupBy(x => x.Date)
            .Select(g => new
            {
                Date = g.Key,
                Votes = g.Count(),
                Weight = g.Sum(x => x.Conf + 0.05),
                AvgConf = g.Average(x => x.Conf),
                Raw = g.OrderByDescending(x => x.Conf).First().Raw,
                AllRaw = g.First().Raw,
            })
            .OrderByDescending(g => g.Weight)
            .ThenByDescending(g => g.Votes)
            .ToList();

        if (groups.Count == 0)
        {
            // Aucune date lue : RawText = texte de la variante au meilleur SIGNAL combiné
            // (arabe « مقاطعة » + mention FR), à confiance égale la plus confiante —
            // jamais la concaténation de toutes les variantes.
            var bestText = ocrResults
                .OrderByDescending(r => _textNorm.ArabicTargetScore(r.Text) + _textNorm.FrenchCertifiedCopyScore(r.Text))
                .ThenByDescending(r => r.MeanConfidence)
                .ThenByDescending(r => r.Text.Length)
                .FirstOrDefault()?.Text ?? allText;
            return Fail(bestText);
        }

        var winner = groups[0];
        var textsWithDate = perResult.Count(x => x.Dates.Count > 0);
        var confidence = winner.AvgConf * (0.65 + 0.35 * ((double)winner.Votes / Math.Max(1, textsWithDate)));
        if (groups.Count > 1 && winner.Weight < 1.25 * groups[1].Weight)
            confidence *= 0.7; // désaccord entre variantes : confiance réduite, revue manuelle probable
        confidence = Math.Clamp(confidence, 0, 0.99);

        return new DateExtractionResult
        {
            Found = true,
            Date = winner.Date,
            NormalizedDate = winner.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RawText = winner.Raw,
            Confidence = confidence,
            CandidateDates = groups.Select(g => g.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList(),
        };
    }

    public int SelectDefaultIndex(IReadOnlyList<DateExtractionResult> dateResults)
    {
        var best = -1;
        var bestConfidence = double.NegativeInfinity;
        for (var i = 0; i < dateResults.Count; i++)
        {
            // Strictement supérieur : en cas d'égalité, le premier (meilleur tampon classé) gagne.
            if (dateResults[i].Confidence > bestConfidence)
            {
                bestConfidence = dateResults[i].Confidence;
                best = i;
            }
        }
        return best;
    }

    private static DateExtractionResult Fail(string raw) => new()
    {
        Found = false,
        Date = null,
        NormalizedDate = null,
        RawText = (raw ?? string.Empty).Trim(),
        Confidence = 0,
    };

    private List<RawCandidate> FindCandidates(string? text)
    {
        var result = new List<RawCandidate>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var s = NormalizeDigits(text);

        // yyyy/MM/dd, yyyy-MM-dd, yyyy.MM.dd
        foreach (Match m in YmdRegex().Matches(s))
        {
            if (TryCreate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), out var d))
                Add(result, d, m.Value);
        }

        // dd/MM/yyyy, dd-MM-yyyy, dd.mm.yyyy (année 2 chiffres tolérée)
        foreach (Match m in DmyRegex().Matches(s))
        {
            var y = int.Parse(m.Groups[3].Value);
            if (y < 100) y += y <= 49 ? 2000 : 1900;
            if (TryCreate(y, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value), out var d))
                Add(result, d, m.Value);
        }

        // dd MMM yyyy / dd MMMM yyyy (FR abrégé ou complet, AR)
        foreach (Match m in TextualRegex().Matches(s))
        {
            var monthToken = _arabic.NormalizeSoft(m.Groups[2].Value.Trim('.'));
            var frToken = StripAccents(m.Groups[2].Value.Trim('.')).ToLowerInvariant();
            int? month = null;
            if (_monthNames.TryGetValue(monthToken, out var mar)) month = mar;
            else if (_monthNames.TryGetValue(frToken, out var mfr)) month = mfr;
            if (month is null) continue;
            if (TryCreate(int.Parse(m.Groups[3].Value), month.Value, int.Parse(m.Groups[1].Value), out var d))
                Add(result, d, m.Value);
        }
        return result;
    }

    private static void Add(List<RawCandidate> list, DateOnly date, string raw)
    {
        var normalizedRaw = Regex.Replace(raw, @"\s+", " ").Trim();
        if (!list.Any(c => c.Date == date && c.Raw == normalizedRaw))
            list.Add(new RawCandidate(date, normalizedRaw));
    }

    private static bool TryCreate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year < 1900 || year > DateTime.Now.Year + 1) return false;
        try { date = new DateOnly(year, month, day); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    internal static string NormalizeDigits(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string StripAccents(string s)
    {
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private Dictionary<string, int> BuildMonthMap()
    {
        var fr = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["janv"] = 1, ["janvier"] = 1, ["fevr"] = 2, ["fevrier"] = 2, ["mars"] = 3, ["avr"] = 4, ["avril"] = 4,
            ["mai"] = 5, ["juin"] = 6, ["juil"] = 7, ["juillet"] = 7, ["aout"] = 8,
            ["sept"] = 9, ["septembre"] = 9, ["oct"] = 10, ["octo"] = 10, ["octobre"] = 10,
            ["nov"] = 11, ["novembre"] = 11, ["dec"] = 12, ["decembre"] = 12,
        };
        var map = new Dictionary<string, int>(fr);
        var ar = new Dictionary<string, int>
        {
            ["يناير"] = 1, ["فبراير"] = 2, ["مارس"] = 3, ["ابريل"] = 4, ["مايو"] = 5, ["يونيو"] = 6,
            ["يوليو"] = 7, ["اغسطس"] = 8, ["سبتمبر"] = 9, ["اكتوبر"] = 10, ["نوفمبر"] = 11, ["ديسمبر"] = 12,
        };
        foreach (var kv in ar) map[_arabic.NormalizeSoft(kv.Key)] = kv.Value;
        return map;
    }

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})[/.\-](?<mo>\d{1,2})[/.\-](?<d>\d{1,2})(?!\d)")]
    private static partial Regex YmdRegex();

    [GeneratedRegex(@"(?<!\d)(?<d>\d{1,2})[/.\-](?<mo>\d{1,2})[/.\-](?<y>\d{4}|\d{2})(?!\d)")]
    private static partial Regex DmyRegex();

    [GeneratedRegex(@"(?<!\d)(?<d>\d{1,2})\s*[\-/]?\s*(?<mon>[A-Za-zÀ-öø-ÿ\u0600-\u06FF]{3,14})\.?\s*[\-/]?\s*(?<y>\d{4})(?!\d)")]
    private static partial Regex TextualRegex();
}
