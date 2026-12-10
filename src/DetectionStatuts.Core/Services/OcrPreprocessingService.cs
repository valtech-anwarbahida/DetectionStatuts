using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Préparation d'image pour OCR : variantes comparées par l'appelant (jamais imposées).
/// gray (CLAHE + upscale), binary (Otsu), adaptive, sharpen (unsharp), denoise (FastNlMeans),
/// ink (encre saturée isolée), deskew/rot:{deg} via IImageOrientationService (canevas expansé).
/// </summary>
public sealed class OcrPreprocessingService : IOcrPreprocessingService
{
    // Cache des images préparées : mêmes octets + même variante => même image.
    // Les relances d'un document (recalcul forcé) évitent ainsi de refaire CLAHE,
    // seuillages, rotations et isolement d'encre déjà calculés.
    private static readonly ConcurrentDictionary<string, byte[]> VariantCache = new(StringComparer.Ordinal);
    private const int VariantCacheCapacity = 128;

    private readonly IImageOrientationService _orientation;
    private readonly ILogger<OcrPreprocessingService> _logger;

    public OcrPreprocessingService(IImageOrientationService orientation, ILogger<OcrPreprocessingService> logger)
    {
        _orientation = orientation; _logger = logger;
    }

    public byte[] PrepareForOcr(byte[] imageBytes, string variant)
    {
        if (imageBytes is null || imageBytes.Length == 0) throw new ArgumentException("Image vide.", nameof(imageBytes));
        var v = (variant ?? "gray").ToLowerInvariant();
        var cacheKey = $"{Convert.ToHexString(SHA256.HashData(imageBytes))}|{v}";
        if (VariantCache.TryGetValue(cacheKey, out var cached)) return cached;
        var prepared = PrepareCore(imageBytes, v);
        if (VariantCache.Count < VariantCacheCapacity) VariantCache.TryAdd(cacheKey, prepared);
        return prepared;
    }

    private byte[] PrepareCore(byte[] imageBytes, string v)
    {
        if (v.StartsWith("rot:") && double.TryParse(v.AsSpan(4), NumberStyles.Float, CultureInfo.InvariantCulture, out var angle))
        {
            var rotated = _orientation.Rotate(imageBytes, angle);
            return PrepareForOcr(rotated, "gray");
        }
        if (v == "deskew")
        {
            var deskewed = _orientation.Deskew(imageBytes);
            return PrepareForOcr(deskewed, "gray");
        }
        if (v.StartsWith("ink-rot:") && double.TryParse(v.AsSpan(8), NumberStyles.Float, CultureInfo.InvariantCulture, out var inkAngle))
        {
            // Encre saturée isolée PUIS redressée : supprime les traits noirs/bleus qui croisent
            // les tampons colorés inclinés (cas réel : mention rouge à ≈ -35°).
            var ink = IsolateSaturatedInk(imageBytes);
            return _orientation.Rotate(ink, inkAngle);
        }
        if (v == "ink") return IsolateSaturatedInk(imageBytes);
        if (v == "red") return IsolateRedInk(imageBytes);

        using var mat = Decode(imageBytes);
        switch (v)
        {
            case "small":
            {
                // Version réduite (~900 px) pour les tests d'orientation rapides : l'identification
                // ne requiert pas la pleine résolution, les coordonnées OCR ne sont pas utilisées ici.
                const int targetWidth = 900;
                if (mat.Width == targetWidth) return EncodePng(mat);
                var scale = (double)targetWidth / mat.Width;
                var resizedSmall = new Mat();
                Cv2.Resize(mat, resizedSmall, new Size(targetWidth, (int)(mat.Height * scale)), interpolation: InterpolationFlags.Cubic);
                return EncodePng(resizedSmall);
            }
            case "preview":
            {
                // Réduction pour OCR pleine page rapide (déclencheurs) : largeur max 600 px.
                const int maxWidth = 600;
                if (mat.Width <= maxWidth) return EncodePng(mat);
                var resized = new Mat();
                var scale = (double)maxWidth / mat.Width;
                Cv2.Resize(mat, resized, new Size(maxWidth, (int)(mat.Height * scale)), interpolation: InterpolationFlags.Cubic);
                return EncodePng(resized);
            }
            case "binary":
            {
                using var gray = ToEnhancedGray(mat);
                using var bin = new Mat();
                Cv2.Threshold(gray, bin, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
                return EncodePng(NormalizeOcrSize(bin));
            }
            case "adaptive":
            {
                using var gray = ToEnhancedGray(mat);
                using var bin = new Mat();
                Cv2.AdaptiveThreshold(gray, bin, 255, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.BinaryInv, 31, 12);
                return EncodePng(NormalizeOcrSize(bin));
            }
            case "sharpen":
            {
                using var gray = ToEnhancedGray(mat);
                using var blurred = new Mat();
                Cv2.GaussianBlur(gray, blurred, new Size(0, 0), 3);
                using var sharpened = new Mat();
                Cv2.AddWeighted(gray, 1.5, blurred, -0.5, 0, sharpened);
                return EncodePng(NormalizeOcrSize(sharpened));
            }
            case "denoise":
            {
                using var gray = ToGray(mat);
                using var denoised = new Mat();
                Cv2.FastNlMeansDenoising(gray, denoised, h: 10, templateWindowSize: 7, searchWindowSize: 21);
                using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
                using var enhanced = new Mat();
                clahe.Apply(denoised, enhanced);
                return EncodePng(NormalizeOcrSize(enhanced));
            }
            default: // "gray"
            {
                using var gray = ToEnhancedGray(mat);
                return EncodePng(NormalizeOcrSize(gray));
            }
        }
    }

    public IReadOnlyList<OcrImageVariant> PrepareVariants(byte[] imageBytes)
    {
        var names = new[] { "gray", "sharpen", "binary", "adaptive", "denoise", "ink" };
        var result = new List<OcrImageVariant>(names.Length);
        foreach (var name in names)
        {
            try { result.Add(new OcrImageVariant { Name = name, ImageBytes = PrepareForOcr(imageBytes, name) }); }
            catch (Exception ex) { _logger.LogDebug(ex, "Variante {Variant} échouée.", name); }
        }
        return result;
    }

    /// <summary>
    /// Isole l'encre ROUGE (teinte 0-12 ou 168-180 en HSV) : la date rouge diagonale devient
    /// du texte noir sur fond blanc, sans supprimer ses pixels pendant le prétraitement.
    /// </summary>
    public byte[] IsolateRedInk(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        using var hsv = new Mat();
        Cv2.CvtColor(mat, hsv, ColorConversionCodes.BGR2HSV);
        using var low = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 60, 50), new Scalar(14, 255, 255), low);
        using var high = new Mat();
        Cv2.InRange(hsv, new Scalar(166, 60, 50), new Scalar(180, 255, 255), high);
        using var mask = new Mat();
        Cv2.BitwiseOr(low, high, mask);
        using var thicken = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        using var dilated = new Mat();
        Cv2.Dilate(mask, dilated, thicken);
        var inkOnly = new Mat(mat.Height, mat.Width, MatType.CV_8UC1, new Scalar(255));
        inkOnly.SetTo(new Scalar(0), dilated);
        return EncodePng(NormalizeOcrSize(inkOnly));
    }

    public byte[] IsolateSaturatedInk(byte[] imageBytes, int saturationThreshold = 35)
    {
        using var mat = Decode(imageBytes);
        using var hsv = new Mat();
        Cv2.CvtColor(mat, hsv, ColorConversionCodes.BGR2HSV);
        using var mask = new Mat();
        Cv2.InRange(hsv, new Scalar(0, saturationThreshold, 40), new Scalar(180, 255, 255), mask);
        using var thicken = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        using var dilated = new Mat();
        Cv2.Dilate(mask, dilated, thicken);
        var inkOnly = new Mat(mat.Height, mat.Width, MatType.CV_8UC1, new Scalar(255));
        inkOnly.SetTo(new Scalar(0), dilated);
        return EncodePng(NormalizeOcrSize(inkOnly));
    }

    private static Mat ToGray(Mat color)
    {
        var gray = new Mat();
        if (color.Channels() == 1) color.CopyTo(gray);
        else Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    private static Mat ToEnhancedGray(Mat color)
    {
        var gray = ToGray(color);
        using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
        var enhanced = new Mat();
        clahe.Apply(gray, enhanced);
        gray.Dispose();
        return enhanced;
    }

    /// <summary>Recalibre pour OCR : upscale si &lt; 900 px de large, downscale si &gt; 1100 px
    /// (les très grands crops ne ralentissent pas l'OCR sans gain de lisibilité).</summary>
    private static Mat NormalizeOcrSize(Mat src)
    {
        const int minWidth = 900, maxWidth = 1100;
        if (src.Width is >= minWidth and <= maxWidth) { var clone = new Mat(); src.CopyTo(clone); return clone; }
        var targetWidth = src.Width < minWidth ? minWidth : maxWidth;
        var scale = (double)targetWidth / src.Width;
        var dst = new Mat();
        Cv2.Resize(src, dst, new Size(targetWidth, (int)(src.Height * scale)), interpolation: InterpolationFlags.Cubic);
        return dst;
    }

    private static Mat Decode(byte[] bytes)
    {
        if (bytes is null || bytes.Length == 0) throw new ArgumentException("Image vide.", nameof(bytes));
        var mat = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (mat.Empty()) throw new InvalidOperationException("Impossible de décoder l'image (OpenCV).");
        return mat;
    }

    private static byte[] EncodePng(Mat mat)
    {
        if (!Cv2.ImEncode(".png", mat, out var bytes) || bytes is null || bytes.Length == 0)
            throw new InvalidOperationException("Échec d'encodage PNG (OpenCV).");
        return bytes;
    }
}
