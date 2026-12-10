using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaddleOCRSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Moteur OCR alternatif PaddleOCR (PaddleOCRSharp, modèles PP-OCR embarqués).
///
/// IMPORTANT : les modèles fournis par le package sont chinois + anglais (dict PP-OCR).
/// Ils ne couvrent PAS l'arabe : pour « مقاطعة », Tesseract (ara) reste indispensable.
/// Utiliser <see cref="RoutingOcrService"/> (mode hybride) plutôt que ce service seul
/// pour les langues arabes.
///
/// Le mode de segmentation Tesseract (PSM) n'a pas d'équivalent : il est ignoré
/// (PaddleOCR fait sa propre détection de lignes).
/// </summary>
public sealed class PaddleOcrService : IOcrService, IDisposable
{
    private readonly OcrOptions _options;
    private readonly ILogger<PaddleOcrService> _logger;
    private readonly ThreadLocal<PaddleOCREngine?> _engines = new(() => null, trackAllValues: true);

    public PaddleOcrService(IOptions<OcrOptions> options, ILogger<PaddleOcrService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public OcrResult Recognize(byte[] imageBytes, string languages, string pageSegMode = "11")
    {
        if (imageBytes is null || imageBytes.Length == 0) throw new ArgumentException("Image vide.", nameof(imageBytes));
        if (languages.Contains("ara", StringComparison.OrdinalIgnoreCase))
            _logger.LogDebug("PaddleOCR sans modèle arabe : la lecture arabe restera de qualité Tesseract uniquement.");

        var engine = GetEngine();
        if (engine is null) return new OcrResult { Text = string.Empty, MeanConfidence = 0, Language = languages };

        try
        {
            var raw = engine.DetectText(imageBytes);
            var words = new List<OcrWord>();
            foreach (var block in raw.TextBlocks ?? new List<TextBlock>())
            {
                var text = block.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text)) continue;
                var (x, y, w, h) = Bounds(block);
                words.Add(new OcrWord
                {
                    Text = text,
                    Confidence = Math.Clamp(block.Score, 0, 1),
                    X = x, Y = y, Width = w, Height = h,
                });
            }
            var mean = words.Count == 0 ? 0 : words.Average(w => w.Confidence);
            return new OcrResult
            {
                Text = raw.Text ?? string.Empty,
                Words = words,
                MeanConfidence = mean,
                Language = languages,
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PaddleOCR a échoué pour une image ({Size} octets).", imageBytes.Length);
            return new OcrResult { Text = string.Empty, MeanConfidence = 0, Language = languages };
        }
    }

    private PaddleOCREngine? GetEngine()
    {
        if (_engines.Value is { } existing) return existing;
        try
        {
            var parameter = new OCRParameter
            {
                use_gpu = false,
                // Un OCR par thread côté pipeline : inutile de sur-paralléliser le moteur natif.
                cpu_math_library_num_threads = 1,
            };
            var engine = new PaddleOCREngine(OCRModelConfig.Default, parameter);
            _engines.Value = engine;
            _logger.LogDebug("Moteur PaddleOCR initialisé (modèles par défaut).");
            return engine;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Initialisation de PaddleOCR impossible ; aucune lecture Paddle pour ce thread.");
            return null;
        }
    }

    /// <summary>Boîte englobante d'un bloc texte (les points sont les coins du quadrilatère).</summary>
    private static (int X, int Y, int Width, int Height) Bounds(TextBlock block)
    {
        var points = block.BoxPoints;
        if (points is null || points.Count == 0) return (0, 0, 0, 0);
        var minX = points.Min(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxX = points.Max(p => p.X);
        var maxY = points.Max(p => p.Y);
        return (minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
    }

    public void Dispose()
    {
        foreach (var engine in _engines.Values) engine?.Dispose();
        _engines.Dispose();
    }
}
