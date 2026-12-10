using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Reconnaissance combinée de date dans un crop de tampon :
/// angles candidats dès le premier tour (estimation ±12°, 0°, et cardinales 90/180/270°
/// car le profil de projection est aveugle aux textes verticaux/inversés) sur encre isolée + gris,
/// OCR fra PSM 11, zones dates resserrées relues en PSM 7/8, parsing FR (mois fuzzy borné),
/// puis replis bornés en temps : balayage fin tous les 15°, encre inversée (texte clair sur fond
/// coloré) et miroir horizontal, tuiles chevauchantes.
/// Si le jour est illisible mais que mois + année sont lus de façon non ambiguë, le résultat
/// expose une date partielle (PartialFound) — jamais de jour inventé.
/// Score par hypothèse = confiance du parsing × qualité OCR, accord entre variantes
/// récompensé — heuristique explicite, pas une probabilité statistique.
/// </summary>
public sealed class DateRecognitionService : IDateRecognitionService
{
    private sealed record Candidate(
        DateOnly Date, string RawMatch, double Score, double Angle, string Config,
        byte[]? RegionCrop, ImageRect? RegionRect);

    private sealed record PartialCandidate(
        int Month, int Year, string RawMatch, double Score, double Angle, string Config,
        byte[]? RegionCrop, ImageRect? RegionRect);

    private readonly IOcrPreprocessingService _preprocessing;
    private readonly IImageOrientationService _orientation;
    private readonly IDateOrientationService _dateOrientation;
    private readonly IDateRegionDetectionService _regions;
    private readonly IFrenchDateParser _parser;
    private readonly IOcrService _ocr;
    private readonly IImageProcessingService _images;
    private readonly ITextNormalizationService _textNorm;
    private readonly ILogger<DateRecognitionService> _logger;

    public DateRecognitionService(
        IOcrPreprocessingService preprocessing,
        IImageOrientationService orientation,
        IDateOrientationService dateOrientation,
        IDateRegionDetectionService regions,
        IFrenchDateParser parser,
        IOcrService ocr,
        IImageProcessingService images,
        ITextNormalizationService textNorm,
        ILogger<DateRecognitionService> logger)
    {
        _preprocessing = preprocessing; _orientation = orientation; _dateOrientation = dateOrientation;
        _regions = regions; _parser = parser; _ocr = ocr; _images = images; _textNorm = textNorm; _logger = logger;
    }

    // Cache de la reconnaissance : même image d'entrée => même résultat (pipeline déterministe).
    // Une relance du document réutilise la reconnaissance déjà calculée au lieu de la refaire.
    private static readonly ConcurrentDictionary<string, DateRecognitionResult> RecognitionCache = new(StringComparer.Ordinal);
    private const int RecognitionCacheCapacity = 16;

    public DateRecognitionResult RecognizeDate(byte[] stampCropBytes)
    {
        var cacheKey = Convert.ToHexString(SHA256.HashData(stampCropBytes));
        if (RecognitionCache.TryGetValue(cacheKey, out var cached)) return cached;
        var result = RecognizeDateCore(stampCropBytes);
        if (RecognitionCache.Count < RecognitionCacheCapacity) RecognitionCache.TryAdd(cacheKey, result);
        return result;
    }

    private DateRecognitionResult RecognizeDateCore(byte[] stampCropBytes)
    {
        var swTotal = Stopwatch.StartNew();
        var candidates = new ConcurrentBag<Candidate>();
        var partialCandidates = new ConcurrentBag<PartialCandidate>();
        var allOcr = new ConcurrentBag<OcrResult>();
        var triedAngles = new List<double>();
        var triedLock = new object();

        void Consider(OcrResult ocr, double angle, string config, byte[]? regionCrop, ImageRect? regionRect)
        {
            allOcr.Add(ocr);
            if (string.IsNullOrWhiteSpace(ocr.Text)) return;
            foreach (var parse in _parser.FindAll(ocr.Text))
            {
                var score = Math.Clamp(parse.Confidence * (0.55 + 0.45 * ocr.MeanConfidence), 0, 0.99);
                candidates.Add(new Candidate(parse.Date, parse.RawMatch, score, angle, config, regionCrop, regionRect));
            }
            foreach (var partial in _parser.FindPartials(ocr.Text))
            {
                var score = Math.Clamp(partial.Confidence * (0.55 + 0.45 * ocr.MeanConfidence), 0, 0.99);
                partialCandidates.Add(new PartialCandidate(
                    partial.Month, partial.Year, partial.RawMatch, score, angle, config, regionCrop, regionRect));
            }
        }

        void MarkTried(double angle)
        {
            lock (triedLock) triedAngles.Add(NormalizeAngle177(angle));
        }

        bool AlreadyTried(double angle, double toleranceDegrees)
        {
            lock (triedLock)
                return triedAngles.Any(t => AngularDiff(t, angle) < toleranceDegrees);
        }

        OcrResult? Ocr(byte[] bytes, string lang, string psm)
        {
            try { return _ocr.Recognize(bytes, lang, psm); }
            catch (Exception ex) { _logger.LogDebug(ex, "OCR date {Lang}/PSM{Mode} échoué.", lang, psm); return null; }
        }

        byte[] inkBytes, grayBytes, redBytes;
        try
        {
            inkBytes = _preprocessing.IsolateSaturatedInk(stampCropBytes);
            grayBytes = _preprocessing.PrepareForOcr(stampCropBytes, "gray");
            redBytes = _preprocessing.PrepareForOcr(stampCropBytes, "red");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Préparation date échouée.");
            return NotFound(allOcr, angle: null);
        }

        var inkForeground = 0.0;
        try { inkForeground = _images.ForegroundRatio(inkBytes); } catch { /* repli gris ci-dessous */ }
        var useInk = inkForeground > 0.002;
        var redForeground = 0.0;
        try { redForeground = _images.ForegroundRatio(redBytes); } catch { /* pas de passe rouge */ }
        var useRed = redForeground > 0.002;

        void TryAngle(double angle)
        {
            MarkTried(angle);
            if (useInk)
            {
                var rotatedInk = _orientation.Rotate(inkBytes, angle);
                var (inkW, inkH) = _images.GetSize(rotatedInk);
                var fullInkRect = new ImageRect(0, 0, inkW, inkH);
                var ocrInk = Ocr(rotatedInk, "fra", "11");
                if (ocrInk is not null)
                {
                    Consider(ocrInk, angle, "fra PSM11 encre", rotatedInk, fullInkRect);
                    var inkHasFullDate = _parser.FindAll(ocrInk.Text).Count > 0;
                    // Zones dates resserrées relues en ligne unique (max 2 zones).
                    foreach (var region in _regions.FindDateRegions(ocrInk, inkW, inkH).Take(1))
                    {
                        var regionCrop = _images.CropWithMargin(rotatedInk, region, 0.25);
                        var ocrRegion = Ocr(regionCrop, "fra", "7");
                        if (ocrRegion is not null)
                        {
                            Consider(ocrRegion, angle, "fra PSM7 encre-zone", regionCrop, region);
                            inkHasFullDate |= _parser.FindAll(ocrRegion.Text).Count > 0;
                        }
                    }
                    // On ne saute le gris que si l'encre a réellement livré une date complète.
                    // Une encre bruitée produit souvent des fragments ≥10 caractères SANS date
                    // (« , | l | CEE | “1 | … ») alors que le texte gris contient la date :
                    // l'ignorer faisait perdre des dates parfaitement lisibles (régression réelle).
                    if (inkHasFullDate) return;
                }
            }
            var rotatedGray = _orientation.Rotate(grayBytes, angle);
            var ocrGray = Ocr(rotatedGray, "fra", "11");
            if (ocrGray is not null)
            {
                var (gw, gh) = _images.GetSize(rotatedGray);
                Consider(ocrGray, angle, "fra PSM11 gris", rotatedGray, new ImageRect(0, 0, gw, gh));
            }
        }

        /// <summary>Lecture rapide une seule source (encre ou gris) : balayages fins et variantes inversée/miroir.</summary>
        void TryAngleSourceOnly(double angle, byte[] source, string config)
        {
            var rotated = _orientation.Rotate(source, angle);
            var (w, h) = _images.GetSize(rotated);
            var ocr = Ocr(rotated, "fra", "11");
            if (ocr is not null)
                Consider(ocr, angle, config, rotated, new ImageRect(0, 0, w, h));
        }

        // Angles candidats en parallèle (moteurs OCR par thread) : budget temps global borné.
        // L'estimation d'angle (coûteuse) est calculée une seule fois et réutilisée pour NotFound.
        var candidateAngles = _dateOrientation.CandidateAngles(stampCropBytes);
        var estimatedAngle = candidateAngles.FirstOrDefault();
        Parallel.ForEach(candidateAngles, angle => TryAngle(angle));

        if (candidates.Count == 0 && useRed && swTotal.Elapsed < TimeSpan.FromSeconds(2.8))
        {
            // Date rouge (souvent diagonale et superposée aux anneaux d'un tampon circulaire) :
            // l'isolement de l'encre ROUGE sépare la date des autres inscriptions avant lecture.
            // Uniquement en repli : aucun coût quand l'encre/gris suffisent.
            var redAngles = new List<double>();
            foreach (var angle in new[] { 0.0, estimatedAngle })
            {
                var normalized = NormalizeAngle177(angle);
                if (redAngles.Any(a => AngularDiff(a, normalized) < 3)) continue;
                redAngles.Add(normalized);
            }
            Parallel.ForEach(redAngles, angle => TryAngleSourceOnly(angle, redBytes, "fra PSM11 rouge"));
        }

        if (candidates.Count == 0 && swTotal.Elapsed < TimeSpan.FromSeconds(2.8))
        {
            // Repli polarités transformées (budget temps borné) :
            // - encre inversée (255-x) : texte clair sur fond coloré, dont l'isolation
            //   d'encre saturée ressort en blanc sur noir ;
            // - miroir horizontal : tampon lu à travers le papier / image retournée.
            try
            {
                var inverted = InvertBytes(useInk ? inkBytes : grayBytes);
                var invAngles = new List<double>();
                foreach (var angle in new[] { 0.0, estimatedAngle, 180.0 })
                {
                    var normalized = NormalizeAngle177(angle);
                    if (invAngles.Any(a => AngularDiff(a, normalized) < 3)) continue;
                    invAngles.Add(normalized);
                }
                Parallel.ForEach(invAngles, angle =>
                    TryAngleSourceOnly(angle, inverted, "fra PSM11 encre-inversee"));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Variante encre inversée indisponible.");
            }
        }

        if (candidates.Count == 0 && swTotal.Elapsed < TimeSpan.FromSeconds(3.0))
        {
            try
            {
                var mirrored = FlipHorizontalBytes(useInk ? inkBytes : grayBytes);
                Parallel.ForEach(new[] { 0.0, 180.0 }, angle =>
                    TryAngleSourceOnly(angle, mirrored, "fra PSM11 encre-miroir"));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Variante miroir indisponible.");
            }
        }

        if (candidates.Count == 0 && swTotal.Elapsed < TimeSpan.FromSeconds(3.0))
        {
            // Repli balayage fin parallèle (tous les 15° entre -75° et +75°, hors angles déjà
            // essayés) sur la source principale : couvre les inclinaisons que l'estimation
            // par projection a manquées, au-delà de ±35°.
            var sweepSource = useInk ? inkBytes : grayBytes;
            var sweepConfig = useInk ? "fra PSM11 encre-balayage30" : "fra PSM11 gris-balayage30";
            var sweepAngles = new List<double>();
            foreach (var angle in Enumerable.Range(-2, 5).Select(i => i * 30.0)
                         .Concat(new[] { estimatedAngle - 25, estimatedAngle + 25 }))
            {
                var normalized = NormalizeAngle177(angle);
                if (sweepAngles.Any(a => AngularDiff(a, normalized) < 7)) continue;
                if (AlreadyTried(normalized, 7)) continue;
                sweepAngles.Add(normalized);
            }
            Parallel.ForEach(sweepAngles, angle =>
            {
                MarkTried(angle);
                TryAngleSourceOnly(angle, sweepSource, sweepConfig);
            });
        }

        if (candidates.Count == 0 && swTotal.Elapsed < TimeSpan.FromSeconds(3.4))
        {
            // Repli bandes horizontales parallèles : la ligne de la date relue seule en
            // PSM 7 (une ligne de texte), sans les anneaux/inscriptions au-dessus et
            // au-dessous qui perturbent la segmentation du crop complet. C'est la passe
            // qui fait ressortir mois+année quand le jour reste illisible.
            try
            {
                var stripAngle = estimatedAngle;
                var stripSource = useInk ? inkBytes : grayBytes;
                var rotatedStripSource = _orientation.Rotate(stripSource, stripAngle);
                var (w, h) = _images.GetSize(rotatedStripSource);
                var bands = new[]
                {
                    new ImageRect(0, 0, w, (int)(h * 0.45)),
                    new ImageRect(0, (int)(h * 0.27), w, (int)(h * 0.45)),
                    new ImageRect(0, (int)(h * 0.55), w, Math.Max(1, h - (int)(h * 0.55))),
                };
                Parallel.ForEach(bands, band =>
                {
                    var crop = _images.CropWithMargin(rotatedStripSource, band, 0.08);
                    var ocrBand = Ocr(crop, "fra", "7");
                    if (ocrBand is not null)
                        Consider(ocrBand, stripAngle, "fra PSM7 bande", crop, band);
                });
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Passe bandes horizontales indisponible.");
            }
        }

        if (candidates.Count == 0 && swTotal.Elapsed < TimeSpan.FromSeconds(3.8))
        {
            // Repli tuiles parallèles : la date noyée dans les inscriptions du tampon (cercles,
            // signatures) est relue isolément dans des vignettes chevauchantes, redressées
            // à l'angle estimé (une date partielle éventuelle ne bloque pas cette recherche
            // du jour : on ne s'arrête que sur une date complète).
            var tileAngle = estimatedAngle;
            var tileSource = useInk ? inkBytes : grayBytes;
            var rotatedTileSource = _orientation.Rotate(tileSource, tileAngle);
            var (w, h) = _images.GetSize(rotatedTileSource);
            var tileW = Math.Max(1, w / 2);
            var tileH = Math.Max(1, h / 2);
            Parallel.ForEach(Enumerable.Range(0, 9), tileIndex =>
            {
                var tx = tileIndex % 3;
                var ty = tileIndex / 3;
                var rect = new ImageRect(tx * w / 4, ty * h / 4, tileW, tileH);
                var tile = _images.CropWithMargin(rotatedTileSource, rect, 0);
                var tile900 = _preprocessing.PrepareForOcr(tile, "small");
                var ocrTile = Ocr(tile900, "fra", "11");
                if (ocrTile is not null)
                    Consider(ocrTile, tileAngle, "fra PSM11 tuile", tile900, rect);
            });
        }

        if (candidates.Count == 0)
        {
            // Aucune date complète : une date partielle mois+année non ambiguë reste un
            // résultat exploitable (le jour sera saisi sur l'image par l'utilisateur).
            if (partialCandidates.Count > 0)
            {
                var winnerP = partialCandidates
                    .GroupBy(c => (c.Month, c.Year))
                    .Select(g => new
                    {
                        g.Key.Month,
                        g.Key.Year,
                        Best = g.OrderByDescending(c => c.Score).First(),
                        GroupScore = Math.Clamp(g.Max(c => c.Score) + 0.03 * (g.Select(c => c.Config).Distinct().Count() - 1), 0, 0.99),
                    })
                    .OrderByDescending(g => g.GroupScore)
                    .First();
                var repP = winnerP.Best;
                _logger.LogInformation(
                    "Date partielle reconnue : {Year:D4}-{Month:D2} (angle {Angle}°, {Config}, score {Score:F2}) — jour illisible.",
                    winnerP.Year, winnerP.Month, repP.Angle, repP.Config, winnerP.GroupScore);
                return new DateRecognitionResult
                {
                    Found = false,
                    PartialFound = true,
                    PartialMonth = winnerP.Month,
                    PartialYear = winnerP.Year,
                    PartialDate = $"{winnerP.Year:D4}-{winnerP.Month:D2}",
                    PartialRawText = repP.RawMatch,
                    PartialConfidence = winnerP.GroupScore,
                    RawText = BestText(allOcr),
                    Confidence = 0,
                    AngleApplied = repP.Angle,
                    OcrConfig = repP.Config,
                    RegionRect = repP.RegionRect,
                    RegionCropBytes = repP.RegionCrop,
                };
            }
            return NotFound(allOcr, angle: estimatedAngle);
        }

        // Accord entre variantes : le groupe de dates avec le meilleur score, bonifié par le nombre de configurations concordantes.
        var winner = candidates
            .GroupBy(c => c.Date)
            .Select(g => new
            {
                Date = g.Key,
                Best = g.OrderByDescending(c => c.Score).First(),
                GroupScore = Math.Clamp(g.Max(c => c.Score) + 0.03 * (g.Select(c => c.Config).Distinct().Count() - 1), 0, 0.99),
            })
            .OrderByDescending(g => g.GroupScore)
            .First();
        var rep = winner.Best;
        _logger.LogInformation("Date reconnue : {Date} (angle {Angle}°, {Config}, score {Score:F2}).",
            winner.Date, rep.Angle, rep.Config, winner.GroupScore);
        return new DateRecognitionResult
        {
            Found = true,
            Date = winner.Date,
            NormalizedDate = winner.Date.ToString("yyyy-MM-dd"),
            RawText = rep.RawMatch,
            Confidence = winner.GroupScore,
            AngleApplied = rep.Angle,
            OcrConfig = rep.Config,
            RegionRect = rep.RegionRect,
            RegionCropBytes = rep.RegionCrop,
        };
    }

    private string BestText(IEnumerable<OcrResult> allOcr)
    {
        var best = allOcr
            .OrderByDescending(r => _textNorm.ArabicTargetScore(r.Text) + _textNorm.FrenchCertifiedCopyScore(r.Text))
            .ThenByDescending(r => r.MeanConfidence)
            .FirstOrDefault()?.Text ?? string.Empty;
        return best.Trim();
    }

    private DateRecognitionResult NotFound(IEnumerable<OcrResult> allOcr, double? angle)
    {
        return new DateRecognitionResult
        {
            Found = false,
            RawText = BestText(allOcr),
            Confidence = 0,
            AngleApplied = angle,
            OcrConfig = "fra (aucune date complète lue)",
        };
    }

    private static double NormalizeAngle177(double angle)
    {
        while (angle > 180) angle -= 360;
        while (angle < -180) angle += 360;
        return angle;
    }

    private static double AngularDiff(double a, double b)
    {
        var diff = Math.Abs(NormalizeAngle177(a) - NormalizeAngle177(b));
        return Math.Min(diff, 360 - diff);
    }

    /// <summary>Inversion des niveaux (255-x) : texte clair sur fond coloré/saturé relu en noir sur blanc.</summary>
    private static byte[] InvertBytes(byte[] bytes)
    {
        using var mat = Cv2.ImDecode(bytes, ImreadModes.Unchanged);
        if (mat.Empty()) throw new InvalidOperationException("Décodage image impossible (inversion).");
        using var inverted = new Mat();
        Cv2.BitwiseNot(mat, inverted);
        if (!Cv2.ImEncode(".png", inverted, out var encoded) || encoded is null)
            throw new InvalidOperationException("Encodage PNG impossible (inversion).");
        return encoded;
    }

    /// <summary>Miroir horizontal (retournement gauche/droite) pour les lectures à travers le papier.</summary>
    private static byte[] FlipHorizontalBytes(byte[] bytes)
    {
        using var mat = Cv2.ImDecode(bytes, ImreadModes.Unchanged);
        if (mat.Empty()) throw new InvalidOperationException("Décodage image impossible (miroir).");
        using var flipped = new Mat();
        Cv2.Flip(mat, flipped, FlipMode.X);
        if (!Cv2.ImEncode(".png", flipped, out var encoded) || encoded is null)
            throw new InvalidOperationException("Encodage PNG impossible (miroir).");
        return encoded;
    }
}
