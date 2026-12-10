using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Détection du tampon de la commune sur l'image de la DERNIÈRE page (seule image reçue).
///
/// Zones candidates (union, dédupliquée par NMS) :
///  a) mots OCR pleine page (image réduite) dont le fuzzy « مقاطعة » est élevé,
///  b) zones OpenCV (groupement de texte + contours + encres saturées).
/// Aucun filtre couleur/forme : un tampon noir/rectangulaire est candidat au même titre.
///
/// Évaluation en **entonnoir borné par le temps** (cible : affichage &lt; 10 s) :
///  - Passe A (parallèle, tous candidats) : gris ara+fra + encre fra, + cardinales 90/180/270 si faible ;
///  - Approfondissement (top 3) : variantes complètes (binaire, rotations −30/−15°, deskew estimé) ;
///  - Polaire (top 1 si toujours faible) : dépliage des textes circulaires.
/// Moteurs Tesseract réutilisés par thread (IOcrService) : aucun rechargement de modèles.
///
/// Critères confirmés de la cible :
///  - mot arabe « مقاطعة » (normalisé/fuzzy) — critère principal historique,
///  - mention française « Copie Certifiée conforme à l'originale » (confirmée le 08/12/2026).
/// Score composite : 0.55×mot-clé + 0.25×mention FR + 0.10×confiance du signal
/// + 0.05×indice « commune » + 0.05×visuel. TOUS les candidats sont conservés et classés ;
/// IsTarget = (mot-clé ≥ 0.72 ET score ≥ 0.55) OU (mention FR ≥ 0.60 ET score ≥ 0.35).
/// L'identification précède toujours l'extraction de date (faite par l'appelant sur le crop cible).
/// </summary>
public sealed class StampDetectionService : IStampDetectionService
{
    private const double TargetKeywordThreshold = ArabicTextNormalizationService.DefaultThreshold; // 0.72
    private const double TargetScoreThreshold = 0.55;
    /// <summary>Mention française confirmée portée par le tampon cible (08/12/2026).</summary>
    public const string CertifiedCopyPhrase = "Copie Certifiée conforme à l'originale";
    // Calibré sur les documents de référence (08/12/2026) : exemple.pdf -> mention lue à 0.75
    // dans le crop cible ; STATUT VALTECH.pdf (mention rouge inclinée ≈ -35° traversée par
    // d'autres tampons) -> 0.62. Le seuil 0.60 (≥4 tokens distinctifs sur 6 reconnus en fuzzy)
    // est intrinsèquement discriminant. À recalibrer en Phase 5 (jeu étiqueté complet).
    private const double FrenchPhraseTargetThreshold = 0.60;
    private const double FrenchPhraseScoreThreshold = 0.35;
    /// <summary>Nombre de candidats approfondis (variantes complètes + orientations + skew).</summary>
    private const int DeepenTopCount = 3;

    private readonly IImageProcessingService _images;
    private readonly IOcrPreprocessingService _preprocessing;
    private readonly IImageOrientationService _orientation;
    private readonly IOcrService _ocr;
    private readonly IArabicTextNormalizationService _arabic;
    private readonly ITextNormalizationService _textNorm;
    private readonly OcrOptions _options;
    private readonly ILogger<StampDetectionService> _logger;

    public StampDetectionService(
        IImageProcessingService images,
        IOcrPreprocessingService preprocessing,
        IImageOrientationService orientation,
        IOcrService ocr,
        IArabicTextNormalizationService arabic,
        ITextNormalizationService textNorm,
        IOptions<OcrOptions> options, ILogger<StampDetectionService> logger)
    {
        _images = images; _preprocessing = preprocessing; _orientation = orientation;
        _ocr = ocr; _arabic = arabic; _textNorm = textNorm;
        _options = options.Value; _logger = logger;
    }

    // Cache des zones OpenCV par empreinte de page (petites listes de rectangles).
    private static readonly ConcurrentDictionary<string, IReadOnlyList<ImageRect>> CandidateCache = new(StringComparer.Ordinal);
    private const int CandidateCacheCapacity = 16;

    private sealed record CandidateEntry(ImageRect Rect, int Priority);

    private sealed class CandidateEvaluation
    {
        public required ImageRect Rect { get; init; }
        public long PageArea { get; init; } = 1;
        public required byte[] Crop { get; init; }
        public List<string> OcrTexts { get; } = new();
        public List<OcrResult> OcrResults { get; } = new();
        public double BestKeyword { get; set; }
        public double BestWordConfidence { get; set; }
        public double BestFrenchPhrase { get; set; }
        public double BestFrenchMeanConf { get; set; }
        public double BestCombined { get; set; } = -1;
        public string BestText { get; set; } = string.Empty;
        public double? TestedSkew { get; set; }
        public int PolarVariantsTested { get; set; }
        public bool Deepened { get; set; }
        public bool SignalWeak => BestFrenchPhrase < 0.85 && BestKeyword < 0.90;
        public double ProvisionalScore => BestKeyword + BestFrenchPhrase;
    }

    public Task<IReadOnlyList<StampCandidate>> DetectAsync(byte[] lastPagePngBytes, int pageNumber, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        var entries = new List<CandidateEntry>();
        var (pageW, pageH) = _images.GetSize(lastPagePngBytes);
        var pageArea = Math.Max(1L, (long)pageW * pageH);

        // a) Zones OpenCV d'abord (rapides) : si elles suffisent, l'OCR pleine page est sauté.
        //    Mise en cache par empreinte de la page : une relance du même document ne refait
        //    pas la génération de candidats (OpenCV déterministe sur la même image).
        var pageHash = Convert.ToHexString(SHA256.HashData(lastPagePngBytes));
        if (!CandidateCache.TryGetValue(pageHash, out var cachedRects))
        {
            cachedRects = _images.GenerateCandidates(lastPagePngBytes).ToList();
            if (CandidateCache.Count < CandidateCacheCapacity) CandidateCache.TryAdd(pageHash, cachedRects);
        }
        foreach (var rect in cachedRects)
            entries.Add(new CandidateEntry(rect, 1));
        _logger.LogInformation("Timing GenerateCandidates : {Ms} ms", sw.ElapsedMilliseconds);
        sw.Restart();

        // b) OCR pleine page RÉDUITE (déclencheurs de zones) seulement si OpenCV a trouvé
        // moins de 3 zones : sur les pages denses, la preview coûte ~2 s sans apport.
        if (entries.Count < 3)
        {
            try
            {
            var preview = _preprocessing.PrepareForOcr(lastPagePngBytes, "preview");
            var (previewW, _) = _images.GetSize(preview);
            var scale = previewW > 0 ? (double)pageW / previewW : 1.0;
            var full = _ocr.Recognize(preview, _options.DefaultLanguages, "11");
            foreach (var word in full.Words)
            {
                var inPage = new OcrWord
                {
                    Text = word.Text,
                    Confidence = word.Confidence,
                    X = (int)Math.Round(word.X * scale),
                    Y = (int)Math.Round(word.Y * scale),
                    Width = (int)Math.Round(word.Width * scale),
                    Height = (int)Math.Round(word.Height * scale),
                };
                var score = _arabic.BestMatchScore(word.Text);
                if (score >= 0.70)
                {
                    entries.Add(new CandidateEntry(ExpandAround(inPage), 2));
                }
                else if (word.Text.Contains("commune", StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(new CandidateEntry(ExpandAround(inPage), 0));
                }
                else
                {
                    // Déclencheur de génération (pré-sélection uniquement) : mot de la mention
                    // française confirmée — la classification reste au scoring.
                    var normalizedWord = _textNorm.NormalizeFrench(word.Text);
                    if (normalizedWord.Contains("certifiee") || normalizedWord.Contains("conforme")
                        || normalizedWord.Contains("originale"))
                    {
                        entries.Add(new CandidateEntry(ExpandAround(inPage), 1));
                    }
                }
            }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OCR pleine page échoué, poursuite avec les seules zones OpenCV.");
            }
            _logger.LogInformation("Timing OCR preview : {Ms} ms", sw.ElapsedMilliseconds);
            sw.Restart();
        }
        else
        {
            _logger.LogDebug("OCR preview sauté : {Count} zones OpenCV suffisantes.", entries.Count);
        }

        var rects = Deduplicate(entries)
            .OrderByDescending(e => e.Priority)
            // Pré-sélection (aucune exclusion définitive des autres zones au-delà du cap) :
            // les boîtes de taille/proportions plausibles pour un tampon d'abord.
            .ThenByDescending(e => IsStampLike(e.Rect, pageArea))
            .ThenByDescending(e => e.Rect.Area)
            .Take(Math.Max(1, _options.MaxCandidates))
            .ToList();

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = cancellationToken,
        };

        // Passe A (parallèle) : tri rapide de tous les candidats.
        var evaluations = new CandidateEvaluation[rects.Count];
        Parallel.ForEach(Enumerable.Range(0, rects.Count), parallelOptions,
            i => evaluations[i] = EvaluateStageA(rects[i].Rect, lastPagePngBytes, pageArea));
        _logger.LogInformation("Timing passe A ({Count} candidats) : {Ms} ms", rects.Count, sw.ElapsedMilliseconds);
        sw.Restart();

        // Approfondissement : top 3 seulement (+ polaire sur le premier si toujours faible).
        if (evaluations.Length > 0)
        {
            var rankedIndexes = evaluations
                .Select((e, i) => (e, i))
                .OrderByDescending(x => x.e.ProvisionalScore)
                .Select(x => x.i)
                .ToList();
            var topIndex = rankedIndexes[0];
            // Les boîtes géantes multi-tampons (>25 % de la page) sont chères à approfondir et
            // peu informatives : on les laisse au résultat de passe A, sauf si aucun candidat
            // plausible n'existe (repli : approfondir le meilleur).
            var deepenIndexes = rankedIndexes.Take(DeepenTopCount)
                .Where(i => evaluations[i].Rect.Area <= 0.25 * pageArea)
                .ToList();
            if (deepenIndexes.Count == 0) deepenIndexes.Add(topIndex);
            DeepenAll(evaluations, deepenIndexes, topIndex, parallelOptions);
            _logger.LogInformation("Timing approfondissement (top {Count}) : {Ms} ms", deepenIndexes.Count, sw.ElapsedMilliseconds);
            sw.Restart();
        }

        var results = evaluations.Select(ev => Finalize(ev, pageNumber)).ToList();
        var ranked = results.OrderByDescending(r => r.Confidence).ToList();
        _logger.LogInformation("{Count} candidats évalués sur la page {Page}; cible(s) : {Targets}.",
            ranked.Count, pageNumber, ranked.Count(r => r.IsTarget));
        return Task.FromResult<IReadOnlyList<StampCandidate>>(ranked);
    }

    private void AddOcr(CandidateEvaluation ev, byte[] bytes, string lang, string psm)
    {
        OcrResult ocr;
        try { ocr = _ocr.Recognize(bytes, lang, psm); }
        catch (Exception ex) { _logger.LogDebug(ex, "OCR variante {Lang}/PSM{Mode} échoué pour un candidat.", lang, psm); return; }
        ApplyOcr(ev, ocr);
    }

    /// <summary>Agrège un résultat OCR dans l'évaluation (appelé sous verrou lors des vagues parallèles).</summary>
    private void ApplyOcr(CandidateEvaluation ev, OcrResult ocr)
    {
        if (!string.IsNullOrWhiteSpace(ocr.Text)) ev.OcrTexts.Add(ocr.Text.Trim());
        ev.OcrResults.Add(ocr);

        var kw = _arabic.BestMatchScore(ocr.Text);
        var wordConf = ocr.Words.Count == 0 ? 0
            : ocr.Words.Max(w => _arabic.BestMatchScore(w.Text) >= kw - 0.05 ? w.Confidence : 0);
        if (kw > ev.BestKeyword) { ev.BestKeyword = kw; ev.BestWordConfidence = wordConf; }
        var fr = _textNorm.FrenchCertifiedCopyScore(ocr.Text);
        if (fr > ev.BestFrenchPhrase) { ev.BestFrenchPhrase = fr; ev.BestFrenchMeanConf = ocr.MeanConfidence; }
        if (kw + fr > ev.BestCombined) { ev.BestCombined = kw + fr; ev.BestText = ocr.Text; }
    }

    /// <summary>
    /// Passe A : gris ara+fra + encre fra ; si signal faible, cardinales 90/180/270 (inversé/vertical).
    /// </summary>
    private CandidateEvaluation EvaluateStageA(ImageRect rect, byte[] pagePng, long pageArea)
    {
        var crop = _images.CropWithMargin(pagePng, rect, 0.15);
        var ev = new CandidateEvaluation { Rect = rect, Crop = crop, PageArea = pageArea };
        var gray = _preprocessing.PrepareForOcr(crop, "gray");
        AddOcr(ev, gray, "ara+fra", "11");
        AddOcr(ev, _preprocessing.PrepareForOcr(crop, "ink"), "fra", "11");
        if (ev.SignalWeak)
        {
            // Tri rapide sur version réduite : rotation 180° (texte inversé, cas fréquent au scan).
            // 90/270° sont testés en approfondissement (top candidats uniquement).
            var graySmall = _preprocessing.PrepareForOcr(gray, "small");
            try { AddOcr(ev, _orientation.Rotate(graySmall, 180.0), "ara+fra", "11"); }
            catch (Exception ex) { _logger.LogDebug(ex, "Rotation 180° échouée pour un candidat."); }
        }
        return ev;
    }

    /// <summary>
    /// Approfondissement de plusieurs candidats en UNE file de tâches parallèles : les variantes
    /// OCR de tous les candidats (au lieu d'être séquentielles par candidat) saturent les cœurs.
    /// Vague 1 : variantes de base. Vague 2 : cardinales 90/270 + skew pour les candidats encore
    /// faibles. Polaire : uniquement le meilleur candidat, si toujours faible et zone plausible.
    /// </summary>
    private void DeepenAll(CandidateEvaluation[] evaluations, List<int> indexes, int topIndex, ParallelOptions options)
    {
        var wave1 = new List<(CandidateEvaluation Ev, string Variant, string Lang, string Psm)>();
        foreach (var i in indexes)
        {
            var ev = evaluations[i];
            ev.Deepened = true;
            wave1.AddRange(new[]
            {
                (ev, "gray", "ara", "11"),
                (ev, "rot:-30", "ara+fra", "11"),
                (ev, "rot:-30", "fra", "6"),
                (ev, "rot:-15", "fra", "11"),
                // Encre isolée redressée : tampons colorés inclinés (mention rouge à ≈ -35°).
                (ev, "ink-rot:-30", "fra", "11"),
                (ev, "ink-rot:-35", "fra", "11"),
                (ev, "ink-rot:-40", "fra", "11"),
            });
        }
        RunOcrWave(wave1, options);

        var wave2 = new List<(CandidateEvaluation Ev, string Variant, string Lang, string Psm)>();
        foreach (var i in indexes)
        {
            var ev = evaluations[i];
            if (!ev.SignalWeak) continue;
            try
            {
                // Cardinales 90/270 (texte vertical) — la 180° est déjà testée en passe A.
                wave2.Add((ev, "gray-rot:90", "ara+fra", "11"));
                wave2.Add((ev, "gray-rot:270", "ara+fra", "11"));
                var skew = _orientation.EstimateSkewAngle(ev.Crop);
                ev.TestedSkew = Math.Round(skew, 1);
                if (Math.Abs(skew) > 1.5) wave2.Add((ev, "deskew", "ara+fra", "11"));
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Skew échoué pour un candidat."); }
        }
        RunOcrWave(wave2, options);

        // Polaire seulement sur une zone plausible de tampon (≤30 % de la page) : une grande
        // boîte multi-tampons rendrait la détection de cercle lente et sans objet.
        var top = evaluations[topIndex];
        if (!top.SignalWeak || top.Rect.Area > 0.30 * top.PageArea) return;
        try
        {
            foreach (var variant in _orientation.GeneratePolarVariants(top.Crop))
            {
                top.PolarVariantsTested++;
                AddOcr(top, variant.ImageBytes, "ara+fra", "11");
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Passe polaire échouée pour un candidat."); }
    }

    /// <summary>Exécute une vague OCR en parallèle puis agrège chaque résultat sous verrou du candidat.</summary>
    private void RunOcrWave(
        List<(CandidateEvaluation Ev, string Variant, string Lang, string Psm)> tasks,
        ParallelOptions options)
    {
        if (tasks.Count == 0) return;
        Parallel.ForEach(tasks, options, t =>
        {
            byte[] bytes;
            try
            {
                bytes = t.Variant.StartsWith("gray-rot:", StringComparison.Ordinal)
                    ? _orientation.Rotate(
                        _preprocessing.PrepareForOcr(t.Ev.Crop, "gray"),
                        double.Parse(t.Variant["gray-rot:".Length..], System.Globalization.CultureInfo.InvariantCulture))
                    : _preprocessing.PrepareForOcr(t.Ev.Crop, t.Variant);
            }
            catch (Exception ex)
            {
                lock (t.Ev) _logger.LogDebug(ex, "Préparation OCR {Variant} échouée pour un candidat.", t.Variant);
                return;
            }
            OcrResult ocr;
            try { ocr = _ocr.Recognize(bytes, t.Lang, t.Psm); }
            catch (Exception ex)
            {
                lock (t.Ev) _logger.LogDebug(ex, "OCR variante {Lang}/PSM{Mode} échoué pour un candidat.", t.Lang, t.Psm);
                return;
            }
            lock (t.Ev) ApplyOcr(t.Ev, ocr);
        });
    }

    private StampCandidate Finalize(CandidateEvaluation ev, int pageNumber)
    {
        var combinedText = string.Join("\n", ev.OcrTexts);
        var secondary = _textNorm.NormalizeFrench(combinedText).Contains("commune") ? 1.0 : 0.0;
        var foreground = 0.0;
        try { foreground = _images.ForegroundRatio(ev.Crop); } catch { /* signal visuel optionnel */ }
        var visual = foreground <= 0 ? 0 : Math.Clamp(0.3 + foreground * 2.0, 0.3, 1.0);

        var signalConfidence = Math.Max(ev.BestWordConfidence, ev.BestFrenchPhrase > 0 ? ev.BestFrenchMeanConf : 0);
        var score = 0.55 * ev.BestKeyword
                  + 0.25 * ev.BestFrenchPhrase
                  + 0.10 * signalConfidence
                  + 0.05 * secondary
                  + 0.05 * visual;
        var isTarget = (ev.BestKeyword >= TargetKeywordThreshold && score >= TargetScoreThreshold)
                    || (ev.BestFrenchPhrase >= FrenchPhraseTargetThreshold && score >= FrenchPhraseScoreThreshold);

        var details = JsonSerializer.Serialize(new
        {
            keywordScore = Math.Round(ev.BestKeyword, 4),
            keywordWordConfidence = Math.Round(ev.BestWordConfidence, 4),
            frenchCertifiedCopyPhrase = CertifiedCopyPhrase,
            frenchPhraseScore = Math.Round(ev.BestFrenchPhrase, 4),
            frenchPhraseOcrConfidence = Math.Round(ev.BestFrenchMeanConf, 4),
            secondaryScore = secondary,
            visualForegroundRatio = Math.Round(foreground, 4),
            visualScore = Math.Round(visual, 4),
            testedSkewDegrees = ev.TestedSkew,
            polarVariantsTested = ev.PolarVariantsTested,
            deepened = ev.Deepened,
            score = Math.Round(score, 4),
            thresholds = new
            {
                keyword = TargetKeywordThreshold,
                score = TargetScoreThreshold,
                frenchPhrase = FrenchPhraseTargetThreshold,
                frenchPhraseScore = FrenchPhraseScoreThreshold,
            },
        });

        return new StampCandidate
        {
            Bounds = ev.Rect,
            Confidence = Math.Clamp(score, 0, 1),
            KeywordScore = ev.BestKeyword,
            DetectedText = ev.BestText?.Trim() ?? string.Empty,
            IsTarget = isTarget,
            CropPngBytes = ev.Crop,
            OcrTexts = ev.OcrTexts.Distinct().ToList(),
            OcrResults = ev.OcrResults,
            ScoringDetails = details,
        };
    }

    private static bool IsStampLike(ImageRect r, long pageArea)
    {
        var ratio = (double)r.Area / pageArea;
        var aspect = (double)r.Width / Math.Max(1, r.Height);
        return ratio is >= 0.005 and <= 0.25 && aspect is >= 0.4 and <= 3.0;
    }

    private static ImageRect ExpandAround(OcrWord word)
    {
        // Fenêtre ≈ 4× la largeur du mot, min 220×140 px (un tampon couvre bien plus que le seul mot).
        var w = Math.Max(220, word.Width * 4);
        var h = Math.Max(140, word.Height * 5);
        var cx = word.X + word.Width / 2;
        var cy = word.Y + word.Height / 2;
        return new ImageRect(Math.Max(0, cx - w / 2), Math.Max(0, cy - h / 2), w, h);
    }

    private static List<CandidateEntry> Deduplicate(List<CandidateEntry> entries)
    {
        var kept = new List<CandidateEntry>();
        foreach (var e in entries.OrderByDescending(x => x.Priority).ThenByDescending(x => x.Rect.Area))
        {
            if (kept.Any(k => ImageProcessingService.IoU(k.Rect, e.Rect) > 0.55)) continue;
            kept.Add(e);
        }
        return kept;
    }

    private static readonly ITextNormalizationService SharedTextNormalization =
        new TextNormalizationService(new ArabicTextNormalizationService());

    /// <summary>Score de la mention française confirmée (voir ITextNormalizationService.FrenchCertifiedCopyScore).</summary>
    public static double FrenchCertifiedCopyScore(string? text)
        => SharedTextNormalization.FrenchCertifiedCopyScore(text);
}
