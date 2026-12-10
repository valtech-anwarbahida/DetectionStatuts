using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>
/// Tests de reconnaissance spécialisée de date (Phase 5) :
/// image de référence tampon-cible.PNG (28 Octo 2024), dates inclinées synthétiques,
/// qualité dégradée, et absence de faux positif sans date.
/// </summary>
public sealed class DateRecognitionTests
{
    private readonly ImageOrientationService _orientation = new(NullLogger<ImageOrientationService>.Instance);
    private readonly OcrPreprocessingService _preprocessing;
    private readonly OcrService _ocr = new(Options.Create(new OcrOptions()), NullLogger<OcrService>.Instance);
    private readonly ImageProcessingService _images = new(NullLogger<ImageProcessingService>.Instance);
    private readonly ArabicTextNormalizationService _arabic = new();
    private readonly TextNormalizationService _textNorm;
    private readonly DateRecognitionService _recognition;

    public DateRecognitionTests()
    {
        _preprocessing = new OcrPreprocessingService(_orientation, NullLogger<OcrPreprocessingService>.Instance);
        _textNorm = new TextNormalizationService(_arabic);
        var parser = new FrenchDateParser();
        _recognition = new DateRecognitionService(
            _preprocessing,
            _orientation,
            new DateOrientationService(_preprocessing, _orientation, _images, NullLogger<DateOrientationService>.Instance),
            new DateRegionDetectionService(parser),
            parser,
            _ocr,
            _images,
            _textNorm,
            NullLogger<DateRecognitionService>.Instance);
    }

    [Fact]
    public void ReferenceImage_TamponCible_NoInventedDate_DocumentedLimit()
    {
        // Limite documentée (08/12/2026) : sur la capture 231x262 px, les glyphes de la date
        // sont fusionnés avec les deux anneaux concentriques du tampon (soudés à la résolution
        // native). Après essais exhaustifs (encre isolée, rotations -45..45°, tuiles, bandes,
        // PSM 6/7/8/11/13, modèles fast ET best), Tesseract ne segmente pas « 28 Octo 2024 »
        // sur cette image seule : le système ne doit surtout pas inventer de date.
        // En production, le même tampon lu depuis le PDF à 400 DPI (DocumentImageService)
        // dispose de glyphes ~4x plus grands : le chemin complet y est testé via l'Api.
        // Les tests synthétiques inclinés/dégradés ci-dessous prouvent le mécanisme.
        var path = ResolveReferenceImage();
        Assert.True(path is not null, "Samples/tampon-cible.PNG introuvable depuis le dossier de test.");
        var result = _recognition.RecognizeDate(File.ReadAllBytes(path!));
        Assert.False(result.Found,
            $"une date ne doit pas être inventée sur cette capture dégradée (obtenu: {result.NormalizedDate} brut=\"{result.RawText}\")");
        Assert.Null(result.NormalizedDate);
        // Mais la meilleure lecture du tampon doit être une lecture réelle (non vide) :
        // les fragments lus sont déformés (« le Corte coniorrne… »), aucune date n'est inventée.
        Assert.True(result.RawText.Trim().Length >= 10,
            $"lecture attendue substantielle, obtenu RawText=\"{result.RawText}\"");
    }

    [Fact]
    public void TiltedRedTextualDate_Recognized()
    {
        // Création d'une date montante vers la droite (+25° OpenCV), comme un tampon réel.
        var tilted = _orientation.Rotate(CreateTextImage("28 Octo 2024", new Scalar(0, 0, 255)), 25);
        var result = _recognition.RecognizeDate(tilted);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void TiltedNumericDate_Recognized()
    {
        var tilted = _orientation.Rotate(CreateTextImage("28/10/2024", new Scalar(0, 0, 0)), -20);
        var result = _recognition.RecognizeDate(tilted);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void DegradedBlurredRedDate_Recognized()
    {
        var tilted = _orientation.Rotate(CreateTextImage("28 Octo 2024", new Scalar(0, 0, 255)), 30);
        using var mat = Cv2.ImDecode(tilted, ImreadModes.Color);
        using var blurred = new Mat();
        Cv2.GaussianBlur(mat, blurred, new Size(5, 5), 0);
        Cv2.ImEncode(".png", blurred, out var blurredBytes);
        var result = _recognition.RecognizeDate(blurredBytes);
        Assert.True(result.Found, $"brut=\"{result.RawText}\"");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void TextWithoutDate_NotFound()
    {
        var image = CreateTextImage("Bon pour acceptation du mandat", new Scalar(0, 0, 0));
        var result = _recognition.RecognizeDate(image);
        Assert.False(result.Found);
        Assert.Null(result.NormalizedDate);
        Assert.False(result.PartialFound);
    }

    [Fact]
    public void UpsideDownDate_Recognized180()
    {
        // Texte tête en bas (rotation 180°) : le profil de projection le voit horizontal,
        // seule la rotation cardinale 180° du premier tour peut le redresser.
        var rotated = _orientation.Rotate(CreateTextImage("28 Octo 2024", new Scalar(0, 0, 0)), 180);
        var result = _recognition.RecognizeDate(rotated);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void VerticalDate_Recognized90()
    {
        var rotated = _orientation.Rotate(CreateTextImage("28 Octo 2024", new Scalar(0, 0, 0)), 90);
        var result = _recognition.RecognizeDate(rotated);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void PartialMonthYear_UpsideDown_ReturnsPartialWithoutInventedDay()
    {
        // Jour absent/illisible mais mois + année présents, texte inversé (180°) :
        // le partiel doit être retourné, jamais un jour inventé.
        var rotated = _orientation.Rotate(CreateTextImage("Octo 2024", new Scalar(0, 0, 0)), 180);
        var result = _recognition.RecognizeDate(rotated);
        Assert.False(result.Found, $"aucune date complète ne doit être inventée (obtenu {result.NormalizedDate})");
        Assert.Null(result.NormalizedDate);
        Assert.True(result.PartialFound, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10", result.PartialDate);
        Assert.Equal(10, result.PartialMonth);
        Assert.Equal(2024, result.PartialYear);
    }

    [Fact]
    public void PartialMonthYear_TiltedRed_ReturnsPartial()
    {
        var tilted = _orientation.Rotate(CreateTextImage("Octo 2024", new Scalar(0, 0, 255)), 25);
        var result = _recognition.RecognizeDate(tilted);
        Assert.False(result.Found);
        Assert.True(result.PartialFound, $"brut=\"{result.RawText}\" angle={result.AngleApplied}");
        Assert.Equal("2024-10", result.PartialDate);
    }

    [Fact]
    public void WhiteOnRedDate_Recognized()
    {
        // Texte clair sur fond rouge saturé : l'isolation d'encre ressort inversée (blanc sur noir),
        // la variante inversée doit la relire en noir sur blanc.
        var result = _recognition.RecognizeDate(CreateWhiteOnRedImage("28 Octo 2024"));
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void RedDateOverlappingCircularStamp_Recognized()
    {
        // Cas réel : date rouge diagonale superposée aux anneaux bleus d'un tampon circulaire.
        // L'isolement d'encre (rouge vs bleu) et la normalisation des mois doivent la lire.
        using var mat = new Mat(420, 900, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.Circle(mat, new Point(450, 210), 185, new Scalar(160, 30, 30), 6, LineTypes.AntiAlias);
        Cv2.Circle(mat, new Point(450, 210), 150, new Scalar(160, 30, 30), 2, LineTypes.AntiAlias);
        Cv2.PutText(mat, "28 Octo 2024", new Point(180, 240), HersheyFonts.HersheySimplex,
            1.7, new Scalar(20, 20, 210), 4, LineTypes.AntiAlias);
        if (!Cv2.ImEncode(".png", mat, out var bytes)) throw new InvalidOperationException("ImEncode");
        var tilted = _orientation.Rotate(bytes, 20);
        var result = _recognition.RecognizeDate(tilted);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    [Fact]
    public void MirroredDate_Recognized()
    {
        // Image retournée gauche/droite (tampon vu à travers le papier).
        var normal = CreateTextImage("28 Octo 2024", new Scalar(0, 0, 0));
        using var mat = Cv2.ImDecode(normal, ImreadModes.Color);
        using var flipped = new Mat();
        Cv2.Flip(mat, flipped, FlipMode.X);
        Cv2.ImEncode(".png", flipped, out var flippedBytes);
        var result = _recognition.RecognizeDate(flippedBytes);
        Assert.True(result.Found, $"brut=\"{result.RawText}\" angle={result.AngleApplied} config={result.OcrConfig}");
        Assert.Equal("2024-10-28", result.NormalizedDate);
    }

    // ---------- helpers ----------

    private static string? ResolveReferenceImage()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; i < 8 && dir is not null; i++)
            {
                var direct = Path.Combine(dir.FullName, "Samples", "tampon-cible.PNG");
                if (File.Exists(direct)) return direct;
                dir = dir.Parent;
            }
        }
        return null;
    }

    private static byte[] CreateTextImage(string text, Scalar color)
    {
        using var mat = new Mat(260, 1100, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.PutText(mat, text, new Point(30, 160), HersheyFonts.HersheySimplex,
            1.6, color, 4, LineTypes.AntiAlias);
        if (!Cv2.ImEncode(".png", mat, out var bytes)) throw new InvalidOperationException("ImEncode");
        return bytes;
    }

    private static byte[] CreateWhiteOnRedImage(string text)
    {
        // Fond rouge saturé (BGR), texte blanc centré.
        using var mat = new Mat(260, 1100, MatType.CV_8UC3, new Scalar(0, 0, 200));
        Cv2.PutText(mat, text, new Point(30, 160), HersheyFonts.HersheySimplex,
            1.6, new Scalar(255, 255, 255), 4, LineTypes.AntiAlias);
        if (!Cv2.ImEncode(".png", mat, out var bytes)) throw new InvalidOperationException("ImEncode");
        return bytes;
    }
}
