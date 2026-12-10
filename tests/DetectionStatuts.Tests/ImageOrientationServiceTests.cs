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
/// Tests des corrections d'orientation (Phase 5) sur images synthétiques :
/// horizontale, inclinée (±20°), tournées 90/180/270°, texte courbé en arc de cercle.
/// Comparaison des scores OCR de la mention confirmée avant/après correction.
/// </summary>
public sealed class ImageOrientationServiceTests
{
    private const string PhraseAscii = "Copie Certifiee conforme a l'originale";

    private readonly ImageOrientationService _orientation = new(NullLogger<ImageOrientationService>.Instance);
    private readonly OcrPreprocessingService _preprocessing;
    private readonly OcrService _ocr = new(Options.Create(new OcrOptions()), NullLogger<OcrService>.Instance);
    private readonly TextNormalizationService _textNorm = new(new ArabicTextNormalizationService());

    public ImageOrientationServiceTests()
    {
        _preprocessing = new OcrPreprocessingService(_orientation, NullLogger<OcrPreprocessingService>.Instance);
    }

    private double FrenchPhraseScore(byte[] imageBytes)
    {
        var gray = _preprocessing.PrepareForOcr(imageBytes, "gray");
        var ocr = _ocr.Recognize(gray, "fra", "11");
        return _textNorm.FrenchCertifiedCopyScore(ocr.Text);
    }

    private double FrenchPhraseScoreAfterDeskew(byte[] imageBytes)
        => FrenchPhraseScore(_orientation.Deskew(imageBytes));

    [Fact]
    public void EstimateSkewAngle_HorizontalText_IsNearZero()
    {
        var estimate = _orientation.EstimateSkewAngle(CreateTextImage());
        Assert.True(Math.Abs(estimate) < 2.5, $"skew={estimate}");
    }

    [Theory]
    [InlineData(20.0)]
    [InlineData(-20.0)]
    [InlineData(12.0)]
    public void Deskew_TiltedText_RecoversConfirmedPhrase(double angle)
    {
        var tilted = _orientation.Rotate(CreateTextImage(), angle);
        var before = FrenchPhraseScore(tilted);
        var after = FrenchPhraseScoreAfterDeskew(tilted);
        Assert.True(after >= 0.75, $"après deskew={after:F2} (avant={before:F2}, angle={angle})");
        Assert.True(after > before, $"avant={before:F2} après={after:F2}");
    }

    [Theory]
    [InlineData(90.0, 270.0)]
    [InlineData(180.0, 180.0)]
    [InlineData(270.0, 90.0)]
    public void CardinalRotations_RotatedBackWithExpandedCanvas_RecoversPhrase(double rotate, double back)
    {
        // Canvas expansé : la rotation d'aller-retour ne doit couper aucun caractère.
        var turned = _orientation.Rotate(CreateTextImage(), rotate);
        var restored = _orientation.Rotate(turned, back);
        var score = FrenchPhraseScore(restored);
        Assert.True(score >= 0.75, $"score={score:F2} (rotation {rotate}° puis {back}°)");
    }

    [Fact]
    public void DetectCircle_OnCircularStamp_FindsCircle()
    {
        var circle = _orientation.DetectCircle(CreateCurvedTextImage());
        Assert.NotNull(circle);
        Assert.True(circle!.Radius is >= 220 and <= 285, $"r={circle.Radius:F0}");
        Assert.True(Math.Abs(circle.CenterX - 350) < 30 && Math.Abs(circle.CenterY - 350) < 30,
            $"centre=({circle.CenterX:F0},{circle.CenterY:F0})");
    }

    [Fact]
    public void CurvedText_PolarUnwrap_ImprovesOcrScore()
    {
        var curved = CreateCurvedTextImage();
        var curvedScore = FrenchPhraseScore(curved);
        var circle = new DetectedCircle { CenterX = 350, CenterY = 350, Radius = 250 };
        var polar = _orientation.PolarUnwrap(curved, circle, innerRatio: 0.55, outerRatio: 0.98);
        var polarScore = FrenchPhraseScore(polar);
        Assert.True(polarScore >= 0.65, $"polaire={polarScore:F2} (courbé={curvedScore:F2})");
        Assert.True(polarScore > curvedScore, $"polaire={polarScore:F2} vs courbé={curvedScore:F2}");
    }

    [Fact]
    public void InkRot_RedTiltedText_RecoversConfirmedPhrase()
    {
        // Mention rouge inclinée (cas réel ≈ -35°) traversée par des traits : l'isolement
        // de l'encre saturée + redressement doit la rendre lisible au français seul.
        // Tampon réel : texte montant vers la droite (création +35°) -> redressement -35°.
        var tiltedRed = _orientation.Rotate(CreateRedTextImage(), 35);
        var inkRot = _preprocessing.PrepareForOcr(tiltedRed, "ink-rot:-35");
        var ocr = _ocr.Recognize(inkRot, "fra", "11");
        var score = _textNorm.FrenchCertifiedCopyScore(ocr.Text);
        Assert.True(score >= 0.75, $"score={score:F2} texte=\"{ocr.Text.Trim()}\"");
    }

    // ---------- fabrique d'images synthétiques ----------

    private static byte[] Encode(Mat mat)
    {
        if (!Cv2.ImEncode(".png", mat, out var bytes)) throw new InvalidOperationException("ImEncode");
        return bytes;
    }

    private static byte[] CreateTextImage()
    {
        using var mat = new Mat(240, 1024, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.PutText(mat, PhraseAscii, new Point(25, 150), HersheyFonts.HersheySimplex,
            1.1, new Scalar(0, 0, 0), 3, LineTypes.AntiAlias);
        return Encode(mat);
    }

    private static byte[] CreateRedTextImage()
    {
        using var mat = new Mat(240, 1024, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.PutText(mat, PhraseAscii, new Point(25, 150), HersheyFonts.HersheySimplex,
            1.1, new Scalar(0, 0, 255), 3, LineTypes.AntiAlias);
        return Encode(mat);
    }

    private byte[] CreateCurvedTextImage()
    {
        using var canvas = new Mat(700, 700, MatType.CV_8UC3, new Scalar(255, 255, 255));
        var center = new Point(350, 350);
        Cv2.Circle(canvas, center, 250, new Scalar(0, 0, 0), 3, LineTypes.AntiAlias);
        const double textRadius = 205;
        var phrase = PhraseAscii;
        for (var i = 0; i < phrase.Length; i++)
        {
            var t = phrase.Length == 1 ? 0.5 : (double)i / (phrase.Length - 1);
            var angleDeg = -170 + 160 * t;                       // arc supérieur, gauche -> droite
            var rad = angleDeg * Math.PI / 180;
            var x = (int)(350 + textRadius * Math.Cos(rad));
            var y = (int)(350 + textRadius * Math.Sin(rad));

            using var patch = new Mat(44, 44, MatType.CV_8UC3, new Scalar(255, 255, 255));
            Cv2.PutText(patch, phrase[i].ToString(), new Point(12, 32), HersheyFonts.HersheySimplex,
                0.7, new Scalar(0, 0, 0), 2, LineTypes.AntiAlias);
            // Caractère orienté tangentiellement, tête vers l'extérieur du cercle :
            // rotation OpenCV = -(angle + 90°) (nulle en haut du cercle).
            var rotated = _orientation.Rotate(Encode(patch), -(angleDeg + 90));
            using var rotatedMat = Cv2.ImDecode(rotated, ImreadModes.Color);
            var px = Math.Clamp(x - rotatedMat.Width / 2, 0, canvas.Width - rotatedMat.Width);
            var py = Math.Clamp(y - rotatedMat.Height / 2, 0, canvas.Height - rotatedMat.Height);
            var rect = new Rect(px, py, rotatedMat.Width, rotatedMat.Height);
            using var roi = new Mat(canvas, rect);
            using var grayPatch = new Mat();
            Cv2.CvtColor(rotatedMat, grayPatch, ColorConversionCodes.BGR2GRAY);
            using var mask = new Mat();
            Cv2.Threshold(grayPatch, mask, 200, 255, ThresholdTypes.BinaryInv);
            rotatedMat.CopyTo(roi, mask);
        }
        return Encode(canvas);
    }
}
