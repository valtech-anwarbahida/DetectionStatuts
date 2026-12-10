using System.Text.RegularExpressions;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Lit la date du document sur la dernière page rendue (repli quand le tampon n'en porte pas).
///
/// Stratégie, par ordre de confiance :
///  1. mention officielle « Fait à … , le &lt;date&gt; » : la date qui suit est la date du document ;
///  2. sinon, une date complète UNIQUE sur la page (deux dates distinctes = ambigu, rien n'est retenu) ;
///  3. sinon, un mois + année UNIQUE (tampon dateur, ex. « JUIN 2023 ») → date partielle, jour jamais inventé.
/// L'OCR se fait en français sur la page réduite (gris/CLAHE), PSM 11 (texte épars).
/// </summary>
public sealed partial class PageDateExtractionService : IPageDateExtractionService
{
    /// <summary>Fenêtre après « Fait » examinée pour trouver la date (couvre « …, le 14 Juin 2023 »).</summary>
    private const int FaitWindowChars = 120;

    private readonly IOcrService _ocr;
    private readonly IOcrPreprocessingService _preprocessing;
    private readonly IFrenchDateParser _parser;
    private readonly ILogger<PageDateExtractionService> _logger;

    public PageDateExtractionService(
        IOcrService ocr,
        IOcrPreprocessingService preprocessing,
        IFrenchDateParser parser,
        ILogger<PageDateExtractionService> logger)
    {
        _ocr = ocr; _preprocessing = preprocessing; _parser = parser; _logger = logger;
    }

    public PageDateResult Extract(byte[] lastPagePngBytes)
    {
        if (lastPagePngBytes is null || lastPagePngBytes.Length == 0) return None();

        var (grayText, grayQuality) = OcrPageText(lastPagePngBytes, "gray");
        var result = ExtractFromText(grayText, grayQuality);
        if (result.Found || result.PartialFound) return result;
        // Seconde chance : encre rouge isolée (dates rouges souvent illisibles en gris).
        var (redText, redQuality) = OcrPageText(lastPagePngBytes, "red");
        if (string.IsNullOrWhiteSpace(redText) || redText == grayText) return result;
        return ExtractFromText(redText, redQuality);
    }

    /// <summary>OCR de la page pour la date du document ; texte vide en cas d'échec.</summary>
    private (string Text, double Quality) OcrPageText(byte[] lastPagePngBytes, string variant)
    {
        try
        {
            var source = _preprocessing.PrepareForOcr(lastPagePngBytes, variant);
            var ocr = _ocr.Recognize(source, "fra", "11");
            return (ocr.Text ?? string.Empty, Math.Clamp(0.6 + 0.4 * ocr.MeanConfidence, 0.6, 1.0));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "OCR de la page ({Variant}) pour la date du document échoué.", variant);
            return (string.Empty, 0.6);
        }
    }

    private PageDateResult ExtractFromText(string text, double quality)
    {
        if (string.IsNullOrWhiteSpace(text)) return None();

        // 1) Mention « Fait à …, le … » : la plus fiable.
        var faitDates = FindFaitDates(text);
        if (faitDates.Count == 1)
        {
            var best = faitDates[0];
            var score = Math.Clamp(best.Parse.Confidence * quality + 0.05, 0, 0.99);
            _logger.LogInformation(
                "Date du document reconnue via « Fait à … le … » : {Date} (score {Score:F2}).",
                best.Date, score);
            return Full(best.Date, score, "Fait à … le … (date du document)", best.Parse.RawMatch);
        }
        if (faitDates.Count > 1)
        {
            // Plusieurs dates différentes après « Fait à » : on ne choisit pas arbitrairement.
            _logger.LogInformation(
                "Mention « Fait à … » ambiguë ({Count} dates distinctes) : aucune date retenue.", faitDates.Count);
            return Partial(text, quality);
        }

        // 2) Une seule date complète sur toute la page.
        var allDates = _parser.FindAll(text)
            .GroupBy(r => r.Date)
            .Select(g => g.OrderByDescending(r => r.Confidence).First())
            .ToList();
        if (allDates.Count == 1)
        {
            var only = allDates[0];
            var score = Math.Clamp(only.Confidence * quality, 0, 0.95);
            _logger.LogInformation(
                "Date du document reconnue (date unique de la page) : {Date} (score {Score:F2}).",
                only.Date, score);
            return Full(only.Date, score, "date unique de la page", only.RawMatch);
        }
        if (allDates.Count > 1)
            _logger.LogInformation(
                "Plusieurs dates distinctes sur la page ({Count}) sans mention « Fait à … » : aucune date retenue.",
                allDates.Count);

        // 3) Repli partiel : mois + année unique (tampon dateur), jamais de jour inventé.
        return Partial(text, quality);
    }

    private List<(DateOnly Date, FrenchDateParseResult Parse)> FindFaitDates(string text)
    {
        var results = new List<(DateOnly, FrenchDateParseResult)>();
        foreach (Match match in FaitRegex().Matches(text))
        {
            var start = match.Index;
            var length = Math.Min(FaitWindowChars, text.Length - start);
            if (length <= 0) continue;
            var window = text.Substring(start, length);
            foreach (var parse in _parser.FindAll(window))
                results.Add((parse.Date, parse));
        }
        // Une seule date distincte attendue ; on renvoie la meilleure lecture par date.
        return results
            .GroupBy(r => r.Item1)
            .Select(g => g.OrderByDescending(r => r.Item2.Confidence).First())
            .OrderByDescending(r => r.Item2.Confidence)
            .ToList();
    }

    private PageDateResult Partial(string text, double quality)
    {
        var partials = _parser.FindPartials(text)
            .GroupBy(p => (p.Month, p.Year))
            .Select(g => g.OrderByDescending(p => p.Confidence).First())
            .ToList();
        if (partials.Count != 1) return None();
        var p = partials[0];
        var score = Math.Clamp(p.Confidence * quality, 0, 0.9);
        _logger.LogInformation(
            "Date partielle du document reconnue : {Year:D4}-{Month:D2} (jour illisible, score {Score:F2}).",
            p.Year, p.Month, score);
        return new PageDateResult
        {
            Found = false,
            PartialFound = true,
            PartialMonth = p.Month,
            PartialYear = p.Year,
            PartialDate = $"{p.Year:D4}-{p.Month:D2}",
            PartialRawText = p.RawMatch,
            PartialConfidence = score,
            RawText = p.RawMatch,
            Confidence = 0,
        };
    }

    private static PageDateResult Full(DateOnly date, double score, string source, string raw) => new()
    {
        Found = true,
        Date = date,
        NormalizedDate = date.ToString("yyyy-MM-dd"),
        Confidence = score,
        Source = source,
        RawText = raw,
    };

    private static PageDateResult None() => new()
    {
        Found = false,
        Confidence = 0,
        RawText = string.Empty,
    };

    // « Fait » puis, dans la fenêtre suivante, « le <date> ». Tolère accents/espaces/casse.
    [GeneratedRegex(@"\bfait\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FaitRegex();
}
