using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>
/// Date du document lue au niveau de la page (repli quand le tampon n'en porte pas), et
/// non-régression du bug « encre bruitée » : le gris lisible ne doit plus être ignoré.
/// </summary>
public sealed class PageDateExtractionTests
{
    // ---------- Date du document (OCR réel sur page synthétique) ----------

    [Fact]
    public void FaitMention_ReturnsDocumentDate()
    {
        var page = CreatePage(
            "Le conseil d'administration décide de nommer Monsieur.",
            "Fait à Rabat, le 14 Juin 2023.",
            "LES ADMINISTRATEURS");
        var result = Service().Extract(page);
        Assert.True(result.Found, $"aucune date lue (raw=\"{result.RawText}\")");
        Assert.Equal("2023-06-14", result.NormalizedDate);
        Assert.Contains("Fait", result.Source ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TwoDistinctDatesWithoutFait_ReturnsNothing_NoInvention()
    {
        var page = CreatePage(
            "Réunion du 12/03/2022",
            "Clôture le 05/11/2023");
        var result = Service().Extract(page);
        Assert.False(result.Found, $"date inventée : {result.NormalizedDate}");
        Assert.False(result.PartialFound, $"partiel alors que ambigu : {result.PartialDate}");
    }

    [Fact]
    public void OnlyMonthYear_ReturnsPartialWithoutDay()
    {
        var page = CreatePage(
            "Cachet officiel",
            "Octo 2024");
        var result = Service().Extract(page);
        Assert.False(result.Found, $"un jour ne doit pas être inventé (obtenu {result.NormalizedDate})");
        Assert.True(result.PartialFound, $"partiel attendu (raw=\"{result.RawText}\")");
        Assert.Equal("2024-10", result.PartialDate);
        Assert.Equal(10, result.PartialMonth);
        Assert.Equal(2024, result.PartialYear);
    }

    [Fact]
    public void NoDateOnPage_ReturnsNothing()
    {
        var page = CreatePage(
            "Bon pour acceptation des fonctions",
            "Le directeur général");
        var result = Service().Extract(page);
        Assert.False(result.Found);
        Assert.False(result.PartialFound);
        Assert.Null(result.NormalizedDate);
    }

    // ---------- Non-régression : encre bruitée mais gris lisible ----------

    [Fact]
    public void DateRecognition_NoisyInkButReadableGray_StillFindsDate()
    {
        var recognition = new DateRecognitionService(
            new FakePreprocessing(),
            new FakeImageOrientation(),
            new FakeDateOrientation(),
            new FakeDateRegions(),
            new FrenchDateParser(),
            new FakeOcr(),
            new FakeImages(),
            new TextNormalizationService(new ArabicTextNormalizationService()),
            NullLogger<DateRecognitionService>.Instance);

        var result = recognition.RecognizeDate(new byte[] { 1, 2, 3 });

        // Ancien comportement : l'encre produisait >10 caractères (sans date) et le gris
        // — qui contient « 14 Juin 2023 » — n'était jamais relu → Found=false.
        Assert.True(result.Found, $"brut=\"{result.RawText}\"");
        Assert.Equal("2023-06-14", result.NormalizedDate);
    }

    // ---------- helpers ----------

    private static PageDateExtractionService Service()
    {
        var orientation = new ImageOrientationService(NullLogger<ImageOrientationService>.Instance);
        var preprocessing = new OcrPreprocessingService(orientation, NullLogger<OcrPreprocessingService>.Instance);
        var ocr = new OcrService(Options.Create(new OcrOptions()), NullLogger<OcrService>.Instance);
        return new PageDateExtractionService(ocr, preprocessing, new FrenchDateParser(), NullLogger<PageDateExtractionService>.Instance);
    }

    private static byte[] CreatePage(params string[] lines)
    {
        var height = 160 * (lines.Length + 1);
        using var mat = new Mat(height, 1600, MatType.CV_8UC3, new Scalar(255, 255, 255));
        var y = 120;
        foreach (var line in lines)
        {
            Cv2.PutText(mat, line, new Point(40, y), HersheyFonts.HersheySimplex,
                1.4, new Scalar(0, 0, 0), 3, LineTypes.AntiAlias);
            y += 150;
        }
        if (!Cv2.ImEncode(".png", mat, out var bytes)) throw new InvalidOperationException("ImEncode");
        return bytes;
    }

    private static readonly byte[] InkMarker = { 0x49, 0x4E, 0x4B };   // "INK"
    private static readonly byte[] GrayMarker = { 0x47, 0x52, 0x41, 0x59 }; // "GRAY"

    /// <summary>L'encre isole un texte bruité &gt;10 caractères SANS date ; le gris contient la date.</summary>
    private sealed class FakeOcr : IOcrService
    {
        public OcrResult Recognize(byte[] imageBytes, string languages, string pageSegMode = "11")
        {
            if (ReferenceEquals(imageBytes, InkMarker))
                return new OcrResult
                {
                    Text = ", | l | CEE | “1 | à | “+ | 4 | en | l L |",
                    MeanConfidence = 0.35,
                    Language = languages,
                };
            if (ReferenceEquals(imageBytes, GrayMarker))
                return new OcrResult
                {
                    Text = "Fait à Rabat, le 14 Juin 2023",
                    MeanConfidence = 0.70,
                    Language = languages,
                };
            return new OcrResult { Text = string.Empty, MeanConfidence = 0, Language = languages };
        }
    }

    private sealed class FakePreprocessing : IOcrPreprocessingService
    {
        public byte[] PrepareForOcr(byte[] imageBytes, string variant)
            => variant == "gray" ? GrayMarker : InkMarker;
        public IReadOnlyList<OcrImageVariant> PrepareVariants(byte[] imageBytes) => Array.Empty<OcrImageVariant>();
        public byte[] IsolateSaturatedInk(byte[] imageBytes, int saturationThreshold = 35) => InkMarker;
    }

    private sealed class FakeDateOrientation : IDateOrientationService
    {
        public double EstimateDateAngle(byte[] stampCropBytes) => 0;
        public IReadOnlyList<double> CandidateAngles(byte[] stampCropBytes) => new[] { 0.0 };
    }

    private sealed class FakeDateRegions : IDateRegionDetectionService
    {
        public IReadOnlyList<ImageRect> FindDateRegions(OcrResult ocr, int imageWidth, int imageHeight)
            => Array.Empty<ImageRect>();
    }

    private sealed class FakeImages : IImageProcessingService
    {
        public (int Width, int Height) GetSize(byte[] imageBytes) => (100, 100);
        public IReadOnlyList<ImageRect> GenerateCandidates(byte[] imageBytes) => Array.Empty<ImageRect>();
        public byte[] CropWithMargin(byte[] imageBytes, ImageRect rect, double marginRatio = 0.15) => imageBytes;
        public double ForegroundRatio(byte[] imageBytes) => 0.05;
    }

    private sealed class FakeImageOrientation : IImageOrientationService
    {
        public double EstimateSkewAngle(byte[] imageBytes) => 0;
        public byte[] Rotate(byte[] imageBytes, double angleDegrees) => imageBytes;
        public byte[] Deskew(byte[] imageBytes) => imageBytes;
        public DetectedCircle? DetectCircle(byte[] imageBytes) => null;
        public IReadOnlyList<DetectedCircle> DetectCircles(byte[] imageBytes) => Array.Empty<DetectedCircle>();
        public byte[] PolarUnwrap(byte[] imageBytes, DetectedCircle circle, double innerRatio = 0.60, double outerRatio = 0.98)
            => imageBytes;
        public IReadOnlyList<PolarUnwrapResult> GeneratePolarVariants(byte[] imageBytes) => Array.Empty<PolarUnwrapResult>();
    }
}
