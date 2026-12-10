// DetectionStatuts.Prototype — PHASE 2
// Usage :
//   dotnet run --project Backend/tools/DetectionStatuts.Prototype -- [chemin.pdf|chemin.png] [--out dossier] [--tessdata dossier]
// Défaut : Samples/exemple.pdf, sortie dans output/prototype-<horodatage>/.
// Pour un PDF, SEULE la dernière page est rendue et analysée (règle métier).
// Sorties : last-page.png, annotated.png, candidate-N.png, result.json. Codes retour :
//   0 = date extraite avec confiance suffisante ; 2 = aucune cible ou revue manuelle ; 1 = erreur d'entrée.
using System.Diagnostics;
using System.Text.Json;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;

var sw = Stopwatch.StartNew();
var (inputArg, outArg, tessdataArg) = ParseArgs(args);
var inputPath = ResolveInput(inputArg);
if (inputPath is null)
{
    Console.Error.WriteLine("Fichier introuvable. Usage : Prototype [chemin.pdf|chemin.png] [--out dossier] [--tessdata dossier]");
    return 1;
}
var outDir = outArg ?? Path.Combine("output", $"prototype-{DateTime.Now:yyyyMMdd-HHmmss}");
Directory.CreateDirectory(outDir);
Console.WriteLine($"Entrée      : {inputPath}");
Console.WriteLine($"Sortie      : {Path.GetFullPath(outDir)}");

var ocrOptions = Options.Create(new OcrOptions { TessDataPath = tessdataArg ?? string.Empty });
IOcrService ocr = new OcrService(ocrOptions, ConsoleLogger<OcrService>.Instance);
IImageProcessingService images = new ImageProcessingService(ConsoleLogger<ImageProcessingService>.Instance);
IArabicTextNormalizationService arabic = new ArabicTextNormalizationService();
ITextNormalizationService textNorm = new TextNormalizationService(arabic);
IImageOrientationService orientation = new ImageOrientationService(ConsoleLogger<ImageOrientationService>.Instance);
IOcrPreprocessingService preprocessing = new OcrPreprocessingService(orientation, ConsoleLogger<OcrPreprocessingService>.Instance);
IStampDetectionService detector = new StampDetectionService(images, preprocessing, orientation, ocr, arabic, textNorm, ocrOptions, ConsoleLogger<StampDetectionService>.Instance);
IDateExtractionService dates = new DateExtractionService(arabic, textNorm);

try
{
    var bytes = await File.ReadAllBytesAsync(inputPath);
    var isPdf = inputPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    LastPageImage lastPage;
    if (isPdf)
    {
        IPdfProcessingService pdf = new PdfProcessingService(ConsoleLogger<PdfProcessingService>.Instance);
        ILastPageProcessingService last = new LastPageProcessingService(pdf,
            Options.Create(new PdfOptions { Dpi = 300 }), ConsoleLogger<LastPageProcessingService>.Instance);
        lastPage = await last.ProcessAsync(bytes);
    }
    else
    {
        using var m = Cv2.ImDecode(bytes, ImreadModes.Color);
        lastPage = new LastPageImage { PngBytes = bytes, Width = m.Width, Height = m.Height, TotalPages = 1, PageNumber = 1 };
    }
    Console.WriteLine($"Pages       : {lastPage.TotalPages} (analysée : {lastPage.PageNumber} — dernière page uniquement)");
    Console.WriteLine($"Image       : {lastPage.Width}x{lastPage.Height} px");

    var lastPagePath = Path.Combine(outDir, "last-page.png");
    await File.WriteAllBytesAsync(lastPagePath, lastPage.PngBytes);

    var candidates = await detector.DetectAsync(lastPage.PngBytes, lastPage.PageNumber);
    Console.WriteLine($"\n{ candidates.Count } candidat(s) classé(s) :");
    for (var i = 0; i < candidates.Count; i++)
    {
        var c = candidates[i];
        Console.WriteLine($"  #{i + 1} score={c.Confidence:F3} mot-clé={c.KeywordScore:F3} cible={c.IsTarget} " +
                          $"boîte=({c.Bounds.X},{c.Bounds.Y},{c.Bounds.Width}x{c.Bounds.Height}) " +
                          $"texte=\"{Flatten(c.DetectedText, 90)}\"");
    }

    // Annotation + crops.
    using (var mat = Cv2.ImDecode(lastPage.PngBytes, ImreadModes.Color))
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            var color = c.IsTarget ? new Scalar(0, 0, 255) : new Scalar(255, 140, 0);
            Cv2.Rectangle(mat, new Point(c.Bounds.X, c.Bounds.Y), new Point(c.Bounds.Right, c.Bounds.Bottom), color, 4);
            Cv2.PutText(mat, $"#{i + 1} {(c.IsTarget ? "CIBLE " : "")}{c.Confidence:F2}",
                new Point(c.Bounds.X, Math.Max(20, c.Bounds.Y - 8)), HersheyFonts.HersheySimplex, 0.9, color, 2);
            if (c.CropPngBytes is not null)
                await File.WriteAllBytesAsync(Path.Combine(outDir, $"candidate-{i + 1}.png"), c.CropPngBytes);
        }
        Cv2.ImEncode(".png", mat, out var annotated);
        await File.WriteAllBytesAsync(Path.Combine(outDir, "annotated.png"), annotated);
    }

    // Dates : crop de CHAQUE tampon cible ; sélection par défaut = confiance la plus élevée.
    var targets = candidates
        .Select((c, i) => (Candidate: c, Rank: i + 1))
        .Where(x => x.Candidate.IsTarget)
        .ToList();
    DateExtractionResult? date = null;
    var targetDates = new List<object>();
    var status = "NoStampFound";
    if (targets.Count > 0)
    {
        var dateResults = targets.Select(x => dates.ExtractFromTexts(x.Candidate.OcrResults)).ToList();
        var selectedLocal = dates.SelectDefaultIndex(dateResults);
        date = dateResults[selectedLocal];
        for (var k = 0; k < targets.Count; k++)
        {
            targetDates.Add(new
            {
                rank = targets[k].Rank,
                date = dateResults[k].NormalizedDate,
                found = dateResults[k].Found,
                confidence = Math.Round(dateResults[k].Confidence, 4),
                isSelected = k == selectedLocal,
            });
        }
        status = date.Found && date.Confidence >= ocrOptions.Value.ManualReviewConfidenceThreshold
            ? "Completed" : "ManualReviewRequired";
        Console.WriteLine($"\nDate par défaut (confiance max={date.Confidence:F3}) : trouvé={date.Found}, valeur={date.NormalizedDate ?? "(aucune)"}, " +
                          $"brut=\"{Flatten(date.RawText, 120)}\" [{targets.Count} cible(s) extraite(s)]");
    }
    else
    {
        Console.WriteLine("\nAucun tampon cible au-dessus des seuils : statut NoStampFound (aucune date produite).");
    }

    var result = new
    {
        inputFile = Path.GetFileName(inputPath),
        status,
        totalPages = lastPage.TotalPages,
        analyzedPageNumber = lastPage.PageNumber,
        imageWidth = lastPage.Width,
        imageHeight = lastPage.Height,
        elapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
        candidates = candidates.Select((c, i) => new
        {
            rank = i + 1,
            x = c.Bounds.X, y = c.Bounds.Y, width = c.Bounds.Width, height = c.Bounds.Height,
            confidence = Math.Round(c.Confidence, 4),
            keywordScore = Math.Round(c.KeywordScore, 4),
            isTarget = c.IsTarget,
            detectedText = Flatten(c.DetectedText, 500),
            ocrTexts = c.OcrTexts.Select(t => Flatten(t, 400)).ToArray(),
            scoringDetails = c.ScoringDetails is null ? (JsonElement?)null : JsonDocument.Parse(c.ScoringDetails).RootElement.Clone(),
        }).ToArray(),
        date = date is null ? null : new
        {
            found = date.Found,
            date = date.NormalizedDate,
            rawText = date.RawText,
            confidence = Math.Round(date.Confidence, 4),
            candidateDates = date.CandidateDates,
        },
        targetDates,
    };
    await File.WriteAllTextAsync(Path.Combine(outDir, "result.json"),
        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    Console.WriteLine($"\nRésultat  : {Path.Combine(outDir, "result.json")} (statut={status}, {sw.Elapsed.TotalSeconds:F1}s)");
    return status == "Completed" ? 0 : 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERREUR : {ex.GetType().Name} — {ex.Message}");
    return 1;
}

static string Flatten(string? s, int max) =>    string.IsNullOrWhiteSpace(s) ? string.Empty :
    (s.Replace("\r", " ").Replace("\n", " ").Trim() is var f && f.Length > max ? f[..max] + "…" : f);

static (string? Input, string? Out, string? Tessdata) ParseArgs(string[] a)
{
    string? input = null, output = null, tess = null;
    for (var i = 0; i < a.Length; i++)
    {
        if (a[i] == "--out" && i + 1 < a.Length) output = a[++i];
        else if (a[i] == "--tessdata" && i + 1 < a.Length) tess = a[++i];
        else if (!a[i].StartsWith("-")) input = a[i];
    }
    return (input, output, tess);
}

static string? ResolveInput(string? input)
{
    if (!string.IsNullOrWhiteSpace(input) && File.Exists(input)) return Path.GetFullPath(input);
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(start);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Samples", "exemple.pdf");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
    }
    return null;
}

/// <summary>Logger console minimal pour le prototype (aucune dépendance externe).</summary>
file sealed class ConsoleLogger<T> : ILogger<T>
{
    public static readonly ConsoleLogger<T> Instance = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Debug;
    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Console.WriteLine($"[{logLevel}] {formatter(state, exception)}{(exception is null ? string.Empty : $" | {exception.GetType().Name}: {exception.Message}")}");
}
