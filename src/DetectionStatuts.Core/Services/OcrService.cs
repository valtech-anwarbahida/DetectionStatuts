using System.Collections.Concurrent;
using System.Security.Cryptography;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tesseract;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// OCR Tesseract via le wrapper .NET (natif x64 inclus dans le package NuGet).
/// Les données tessdata (ara/fra) sont résolues automatiquement : option explicite,
/// TESSDATA_PREFIX, dossier "tessdata" de l'application, ou remontée des parents
/// du dossier courant/binaire à la recherche du dossier tessdata du dépôt.
/// </summary>
public sealed class OcrService : IOcrService
{
    // Mémoire OCR : une même image (octets identiques) avec la même langue et le même PSM
    // produit toujours le même résultat. Les relances d'un document (recalcul forcé)
    // réutilisent donc l'OCR déjà calculé au lieu de relancer Tesseract.
    private static readonly ConcurrentDictionary<string, OcrResult> OcrCache = new(StringComparer.Ordinal);
    private const int OcrCacheCapacity = 256;

    private readonly OcrOptions _options;
    private readonly ILogger<OcrService> _logger;
    private string? _resolvedTessDataPath;
    // Moteurs Tesseract réutilisés par thread (un par langue) : la création d'un moteur
    // recharge les modèles ara/fra — coût majeur répété à chaque appel. Chaque thread a
    // sa propre instance (Process n'est pas concurrentiel sur une même instance).
    private readonly ThreadLocal<Dictionary<string, TesseractEngine>> _engines =
        new(() => new Dictionary<string, TesseractEngine>(StringComparer.OrdinalIgnoreCase));

    public OcrService(IOptions<OcrOptions> options, ILogger<OcrService> logger)
    {
        _options = options.Value; _logger = logger;
    }

    public OcrResult Recognize(byte[] imageBytes, string languages, string pageSegMode = "11")
    {
        if (imageBytes is null || imageBytes.Length == 0) throw new ArgumentException("Image vide.", nameof(imageBytes));
        var tessDataPath = ResolveTessDataPath();
        var psm = ParsePsm(pageSegMode);
        var cacheKey = CacheKey(imageBytes, languages, pageSegMode);
        if (OcrCache.TryGetValue(cacheKey, out var cached))
        {
            _logger.LogDebug("OCR [{Lang}] PSM{mode} : cache hit.", languages, pageSegMode);
            return cached;
        }
        var engine = GetEngine(languages, tessDataPath);
        using var pix = Pix.LoadFromMemory(imageBytes);
        using var page = engine.Process(pix, psm);
        var text = page.GetText() ?? string.Empty;

        var words = new List<OcrWord>();
        using (var iter = page.GetIterator())
        {
            try
            {
                iter.Begin();
                do
                {
                    var wordText = iter.GetText(PageIteratorLevel.Word)?.Trim();
                    if (string.IsNullOrWhiteSpace(wordText)) continue;
                    float conf = 0;
                    try { conf = iter.GetConfidence(PageIteratorLevel.Word); } catch { /* mot sans confiance */ }
                    if (!iter.TryGetBoundingBox(PageIteratorLevel.Word, out var box)) continue;
                    words.Add(new OcrWord
                    {
                        Text = wordText,
                        Confidence = Math.Clamp(conf / 100.0, 0, 1),
                        X = box.X1, Y = box.Y1,
                        Width = Math.Max(0, box.X2 - box.X1),
                        Height = Math.Max(0, box.Y2 - box.Y1),
                    });
                } while (iter.Next(PageIteratorLevel.Word));
            }
            catch (InvalidOperationException)
            {
                // Itérateur vide (page sans mot) : Words reste vide, le texte global suffit.
            }
        }
        var mean = words.Count == 0 ? 0 : words.Average(w => w.Confidence);
        _logger.LogDebug("OCR [{Lang}] : {Words} mots, confiance {Conf:P0}.", languages, words.Count, mean);
        var result = new OcrResult { Text = text, Words = words, MeanConfidence = mean, Language = languages };
        if (OcrCache.Count < OcrCacheCapacity) OcrCache.TryAdd(cacheKey, result);
        return result;
    }

    private TesseractEngine GetEngine(string languages, string tessDataPath)
    {
        var engines = _engines.Value!;
        if (!engines.TryGetValue(languages, out var engine))
        {
            engine = new TesseractEngine(tessDataPath, languages, EngineMode.Default);
            engines[languages] = engine;
        }
        return engine;
    }

    internal string ResolveTessDataPath()
    {
        if (_resolvedTessDataPath is not null) return _resolvedTessDataPath;
        var searched = new List<string>();
        void Consider(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            searched.Add(path);
            if (File.Exists(Path.Combine(path, "ara.traineddata")) && File.Exists(Path.Combine(path, "fra.traineddata")))
                _resolvedTessDataPath = path;
        }
        Consider(_options.TessDataPath);
        Consider(Environment.GetEnvironmentVariable("TESSDATA_PREFIX"));
        Consider(Path.Combine(AppContext.BaseDirectory, "tessdata"));
        Consider(Path.Combine(Directory.GetCurrentDirectory(), "tessdata"));
        if (_resolvedTessDataPath is null)
        {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                var dir = new DirectoryInfo(start);
                for (var i = 0; i < 8 && dir is not null; i++)
                {
                    Consider(Path.Combine(dir.FullName, "tessdata"));
                    Consider(Path.Combine(dir.FullName, "Backend", "tessdata"));
                    dir = dir.Parent;
                    if (_resolvedTessDataPath is not null) break;
                }
                if (_resolvedTessDataPath is not null) break;
            }
        }
        if (_resolvedTessDataPath is null)
            throw new FileNotFoundException(
                $"Dossiers tessdata introuvables (ara.traineddata/fra.traineddata). Recherchés : {string.Join(" ; ", searched.Distinct())}. " +
                "Renseignez Ocr:TessDataPath ou la variable TESSDATA_PREFIX.");
        _logger.LogDebug("tessdata résolu : {Path}", _resolvedTessDataPath);
        return _resolvedTessDataPath;
    }

    /// <summary>Clé du cache : empreinte de l'image + langue + PSM (aucune collision de configuration).</summary>
    private static string CacheKey(byte[] imageBytes, string languages, string pageSegMode)
        => $"{Convert.ToHexString(SHA256.HashData(imageBytes))}|{languages}|{pageSegMode}";

    private static PageSegMode ParsePsm(string pageSegMode) => pageSegMode switch
    {
        "6" => PageSegMode.SingleBlock,
        "7" => PageSegMode.SingleLine,
        "8" => PageSegMode.SingleWord,
        "13" => PageSegMode.RawLine,
        "3" => PageSegMode.Auto,
        "4" => PageSegMode.SingleColumn,
        _ => PageSegMode.SparseText,
    };
}
