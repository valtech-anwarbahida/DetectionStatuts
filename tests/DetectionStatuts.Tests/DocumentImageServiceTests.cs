using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>Rendu direct de la région du tampon à 400 DPI depuis le PDF (bounds Pdfium).</summary>
public sealed class DocumentImageServiceTests
{
    [Fact]
    public void RenderRegion_StampAreaAt400Dpi_ContainsStampText()
    {
        var path = ResolveSamplesFile("exemple.pdf");
        Assert.True(path is not null, "Samples/exemple.pdf introuvable.");
        var pdf = new PdfProcessingService(NullLogger<PdfProcessingService>.Instance);
        var images = new ImageProcessingService(NullLogger<ImageProcessingService>.Instance);
        var service = new DocumentImageService(pdf, images, NullLogger<DocumentImageService>.Instance);
        var ocr = new OcrService(Options.Create(new OcrOptions()), NullLogger<OcrService>.Instance);
        var preprocessing = new OcrPreprocessingService(
            new ImageOrientationService(NullLogger<ImageOrientationService>.Instance),
            NullLogger<OcrPreprocessingService>.Instance);

        // Boîte du tampon cible détectée à 300 DPI sur la dernière page (1515,1980,741x848).
        var region = service.RenderRegion(File.ReadAllBytes(path!), new ImageRect(1515, 1980, 741, 848), sourceDpi: 300, targetDpi: 400);
        Assert.NotEmpty(region);
        using var mat = Cv2.ImDecode(region, ImreadModes.Grayscale);
        Assert.False(mat.Empty());
        // 741x848 à 300 DPI -> ~988x1131 à 400 DPI (recadrage natif à la résolution cible).
        Assert.InRange(mat.Width, 950, 1030);
        Assert.InRange(mat.Height, 1090, 1170);

        // La région rendue est bien celle du tampon (pas un renvoi vertical) :
        // l'encre redressée y lit des fragments de la mention confirmée.
        var inkRot = preprocessing.PrepareForOcr(region, "ink-rot:-30");
        var text = ocr.Recognize(inkRot, "fra", "11").Text;
        Assert.True(
            text.Contains("confor", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Octo", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Certifi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("2024", StringComparison.OrdinalIgnoreCase),
            $"région inattendue, texte lu : \"{text.Trim()}\"");
    }

    private static string? ResolveSamplesFile(string fileName)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; i < 8 && dir is not null; i++)
            {
                var direct = Path.Combine(dir.FullName, "Samples", fileName);
                if (File.Exists(direct)) return direct;
                dir = dir.Parent;
            }
        }
        return null;
    }
}
