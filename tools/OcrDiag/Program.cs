using System.Text;
using System.Text.RegularExpressions;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;

// Diagnostic OCR hors production.
//  - Sans argument : analyse tous les crops de tampons du dossier Storage courant.
//  - --page <image> : OCR pleine page, liste les lignes contenant un motif date/année.
//  - <fichier...>   : analyse les crops indiqués avec plusieurs variantes.

var orientation = new ImageOrientationService(NullLogger<ImageOrientationService>.Instance);
var preprocessing = new OcrPreprocessingService(orientation, NullLogger<OcrPreprocessingService>.Instance);
// Comparaison de moteurs : OCR_ENGINE=Tesseract (défaut) | Paddle | Hybrid.
var engineName = (Environment.GetEnvironmentVariable("OCR_ENGINE") ?? "Tesseract").ToLowerInvariant();
var ocrOptions = Options.Create(new OcrOptions());
IOcrService ocr = engineName switch
{
    "paddle" => new PaddleOcrService(ocrOptions, NullLogger<PaddleOcrService>.Instance),
    "hybrid" => new RoutingOcrService(
        new OcrService(ocrOptions, NullLogger<OcrService>.Instance),
        new PaddleOcrService(ocrOptions, NullLogger<PaddleOcrService>.Instance)),
    _ => new OcrService(ocrOptions, NullLogger<OcrService>.Instance),
};
var images = new ImageProcessingService(NullLogger<ImageProcessingService>.Instance);
var arabic = new ArabicTextNormalizationService();
var textNorm = new TextNormalizationService(arabic);
var parser = new FrenchDateParser();
var recognition = new DateRecognitionService(
    preprocessing, orientation,
    new DateOrientationService(preprocessing, orientation, images, NullLogger<DateOrientationService>.Instance),
    new DateRegionDetectionService(parser), parser, ocr, images, textNorm,
    NullLogger<DateRecognitionService>.Instance);
var pageDates = new PageDateExtractionService(ocr, preprocessing, parser, NullLogger<PageDateExtractionService>.Instance);

if (args.Length >= 2 && args[0] == "--page")
{
    AnalyzePage(args[1]);
    return;
}

if (args.Length >= 2 && args[0] == "--paddle")
{
    // Comparaison du moteur PaddleOCR (modèles PP-OCR embarqués) sur les mêmes images.
    using var paddle = new PaddleOcrService(Options.Create(new OcrOptions()), new ConsoleLogger<PaddleOcrService>());
    foreach (var file in args.Skip(1))
    {
        var bytes = File.ReadAllBytes(file);
        Console.WriteLine(new string('=', 100));
        Console.WriteLine(Path.GetFileName(file));
        var swP = System.Diagnostics.Stopwatch.StartNew();
        var r = paddle.Recognize(bytes, "fra", "11");
        swP.Stop();
        Console.WriteLine($"PADDLE ({swP.ElapsedMilliseconds} ms) conf={r.MeanConfidence:F2} \"{Collapse(r.Text)}\"");
        foreach (var w in r.Words.Take(25))
            Console.WriteLine($"  [{w.Confidence:F2}] {w.Text}");
    }
    return;
}

if (args.Length >= 2 && args[0] == "--detect")
{
    // Mesure isolée de la détection de tampons (passe A parallèle + approfondissement).
    var detection = new StampDetectionService(
        images, preprocessing, orientation, ocr, arabic, textNorm,
        Options.Create(new OcrOptions()), NullLogger<StampDetectionService>.Instance);
    var pageBytes = File.ReadAllBytes(args[1]);
    for (var run = 0; run < 2; run++)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var found = await detection.DetectAsync(pageBytes, 1);
        sw.Stop();
        Console.WriteLine($"DETECT run {run + 1}: {sw.ElapsedMilliseconds} ms, {found.Count} candidats, cible(s) : {found.Count(c => c.IsTarget)}");
        foreach (var c in found.Take(8))
            Console.WriteLine($"  {c.Bounds.Width}x{c.Bounds.Height} conf={c.Confidence:F2} target={c.IsTarget}");
    }
    return;
}

var files = args.Length > 0 ? args : DiscoverStamps();
if (files.Length == 0)
{
    Console.WriteLine("Aucune image à analyser.");
    return;
}

foreach (var file in files)
{
    Console.WriteLine();
    Console.WriteLine(new string('=', 100));
    Console.WriteLine(Path.GetFileName(file));
    var bytes = File.ReadAllBytes(file);
    var (w, h) = images.GetSize(bytes);
    Console.WriteLine($"Taille: {w}x{h}  ({bytes.Length} octets)");

    var sw = System.Diagnostics.Stopwatch.StartNew();
    var res = recognition.RecognizeDate(bytes);
    sw.Stop();
    Console.WriteLine($"PIPELINE ({sw.ElapsedMilliseconds} ms) Found={res.Found} Partial={res.PartialFound} " +
                      $"Date={res.NormalizedDate ?? "-"} PartialDate={res.PartialDate ?? "-"} " +
                      $"Angle={res.AngleApplied} Config={res.OcrConfig}");
    Console.WriteLine($"  RawText=\"{Collapse(res.RawText)}\"");

    var variants = new (string Name, byte[] Bytes, string Lang, string Psm)[]
    {
        ("gray fra PSM11", preprocessing.PrepareForOcr(bytes, "gray"), "fra", "11"),
        ("gray fra PSM7", preprocessing.PrepareForOcr(bytes, "gray"), "fra", "7"),
        ("gray fra PSM6", preprocessing.PrepareForOcr(bytes, "gray"), "fra", "6"),
        ("binary fra PSM11", preprocessing.PrepareForOcr(bytes, "binary"), "fra", "11"),
        ("adaptive fra PSM11", preprocessing.PrepareForOcr(bytes, "adaptive"), "fra", "11"),
        ("sharpen fra PSM11", preprocessing.PrepareForOcr(bytes, "sharpen"), "fra", "11"),
        ("ink fra PSM11", preprocessing.PrepareForOcr(bytes, "ink"), "fra", "11"),
        ("ink fra PSM7", preprocessing.PrepareForOcr(bytes, "ink"), "fra", "7"),
        ("red fra PSM11", preprocessing.PrepareForOcr(bytes, "red"), "fra", "11"),
        ("red fra PSM6", preprocessing.PrepareForOcr(bytes, "red"), "fra", "6"),
    };

    foreach (var (name, data, lang, psm) in variants)
    {
        try
        {
            var r = ocr.Recognize(data, lang, psm);
            var text = Collapse(r.Text);
            if (text.Length == 0) continue;
            Console.WriteLine($"  [{name,-20}] conf={r.MeanConfidence:F2} \"{text}\"");
        }
        catch (Exception ex) { Console.WriteLine($"  [{name,-20}] ERREUR {ex.Message}"); }
    }

    foreach (var (label, source) in new[]
             {
                 ("gray", preprocessing.PrepareForOcr(bytes, "gray")),
                 ("ink", preprocessing.PrepareForOcr(bytes, "ink")),
                 ("binary", preprocessing.PrepareForOcr(bytes, "binary")),
             })
    {
        foreach (var scaleFactor in new[] { 2.0, 3.0 })
        {
            try
            {
                using var mat = Cv2.ImDecode(source, ImreadModes.Grayscale);
                using var up = new Mat();
                Cv2.Resize(mat, up, new Size((int)(mat.Width * scaleFactor), (int)(mat.Height * scaleFactor)),
                    interpolation: InterpolationFlags.Cubic);
                Cv2.ImEncode(".png", up, out var upBytes);
                var r = ocr.Recognize(upBytes, "fra", "11");
                var text = Collapse(r.Text);
                if (text.Length == 0) continue;
                Console.WriteLine($"  [{label} x{scaleFactor,-3} PSM11   ] conf={r.MeanConfidence:F2} \"{text}\"");
            }
            catch (Exception ex) { Console.WriteLine($"  [{label} x{scaleFactor}] ERREUR {ex.Message}"); }
        }
    }

    try
    {
        foreach (var polar in orientation.GeneratePolarVariants(bytes))
        {
            var r = ocr.Recognize(polar.ImageBytes, "fra", "11");
            var text = Collapse(r.Text);
            if (text.Length == 0) continue;
            Console.WriteLine($"  [{polar.Name,-20}] conf={r.MeanConfidence:F2} \"{text}\"");
        }
    }
    catch (Exception ex) { Console.WriteLine($"  [polar] ERREUR {ex.Message}"); }
}

void AnalyzePage(string file)
{
    Console.WriteLine(new string('=', 100));
    Console.WriteLine("PAGE " + Path.GetFileName(file));
    var bytes = File.ReadAllBytes(file);
    var (w, h) = images.GetSize(bytes);
    Console.WriteLine($"Taille: {w}x{h}");

    var pageSw = System.Diagnostics.Stopwatch.StartNew();
    var pageDate = pageDates.Extract(bytes);
    pageSw.Stop();
    Console.WriteLine($"PAGE-DATE ({pageSw.ElapsedMilliseconds} ms) Found={pageDate.Found} " +
                      $"Date={pageDate.NormalizedDate ?? "-"} Partial={pageDate.PartialDate ?? "-"} " +
                      $"Conf={pageDate.Confidence:F2} Source={pageDate.Source ?? "-"} Raw=\"{Collapse(pageDate.RawText)}\"");

    // OCR pleine page : brut ara+fra puis fra, à échelle réduite (0.5) pour la vitesse.
    var pageDateRegex = new Regex(@"(?<!\d)(\d{1,2}\s*[/.\-]\s*\d{1,2}\s*[/.\-]\s*\d{2,4}|\d{4}\s*[/.\-]\s*\d{1,2}\s*[/.\-]\s*\d{1,2}|\b(19|20)\d{2}\b)", RegexOptions.Compiled);
    var monthRegex = new Regex(@"(janv|fevr|févr|mars|avr|mai|juin|juil|aout|août|sept|oct|nov|dec|déc)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    foreach (var (label, lang, psm, scale) in new[]
             {
                 ("fra full PSM11", "fra", "11", 1.0),
                 ("ara+fra full PSM11", "ara+fra", "11", 1.0),
                 ("fra preview PSM11", "fra", "11", 0.5),
                 ("red fra PSM11", "fra", "11", -1.0),
                 ("red fra PSM6", "fra", "6", -1.0),
             })
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var source = scale < 0
                ? preprocessing.PrepareForOcr(bytes, "red")
                : scale < 1.0
                    ? Scale(bytes, scale)
                    : preprocessing.PrepareForOcr(bytes, "gray");
            var r = ocr.Recognize(source, lang, psm);
            sw.Stop();
            Console.WriteLine($"\n--- {label} ({sw.ElapsedMilliseconds} ms, {r.Words.Count} mots, encre {images.ForegroundRatio(source):P1}) ---");
            var lines = Regex.Split(r.Text ?? string.Empty, "\r?\n");
            var shown = 0;
            foreach (var line in lines)
            {
                var clean = Collapse(line);
                if (clean.Length == 0) continue;
                // Les variantes « red » sont affichées intégralement (peu de mots) pour diagnostic.
                var isRed = label.StartsWith("red", StringComparison.Ordinal);
                if (!isRed && !pageDateRegex.IsMatch(clean) && !monthRegex.IsMatch(clean)) continue;
                if (isRed && shown++ >= 25) break;
                Console.WriteLine($"  > {clean}");
            }
            // Tous les mots contenant une année à 4 chiffres, avec position.
            foreach (var word in r.Words)
            {
                if (!Regex.IsMatch(word.Text, @"\d{4}")) continue;
                Console.WriteLine($"  year-word \"{word.Text}\" conf={word.Confidence:F2} @ {word.X},{word.Y} {word.Width}x{word.Height}");
            }
        }
        catch (Exception ex) { Console.WriteLine($"  [{label}] ERREUR {ex.Message}"); }
    }
}

byte[] Scale(byte[] bytes, double factor)
{
    using var mat = Cv2.ImDecode(bytes, ImreadModes.Color);
    using var resized = new Mat();
    Cv2.Resize(mat, resized, new Size((int)(mat.Width * factor), (int)(mat.Height * factor)),
        interpolation: InterpolationFlags.Area);
    using var gray = new Mat();
    Cv2.CvtColor(resized, gray, ColorConversionCodes.BGR2GRAY);
    using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
    using var enhanced = new Mat();
    clahe.Apply(gray, enhanced);
    Cv2.ImEncode(".png", enhanced, out var outBytes);
    return outBytes;
}

static string Collapse(string? text)
    => Regex.Replace((text ?? string.Empty).Replace("\r", " ").Replace("\n", " | "), @"\s+", " ").Trim();

static string[] DiscoverStamps()
{
    var root = new DirectoryInfo(Directory.GetCurrentDirectory());
    for (var i = 0; i < 8 && root is not null; i++)
    {
        var stampDir = Path.Combine(root.FullName, "Backend", "Storage", "documents", "2026", "12", "stamps");
        if (Directory.Exists(stampDir))
            return Directory.GetFiles(stampDir, "*.png")
                .Where(f => !f.Contains("-lastpage"))
                .OrderByDescending(f => new FileInfo(f).LastWriteTime)
                .ThenBy(f => f)
                .ToArray();
        root = root.Parent;
    }
    return Array.Empty<string>();
}

/// <summary>Logger console minimal pour les diagnostics (OcrDiag n'a pas de conteneur DI).</summary>
sealed class ConsoleLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
        TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel < Microsoft.Extensions.Logging.LogLevel.Information && exception is null) return;
        Console.WriteLine($"[{logLevel}] {formatter(state, exception)}");
        if (exception is not null) Console.WriteLine(exception);
    }
}
