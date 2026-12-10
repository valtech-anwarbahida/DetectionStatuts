using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Prétraitement OpenCV + génération de zones candidates (dernière page uniquement, en amont).
/// Stratégies complémentaires, AUCUN filtre couleur/forme éliminatoire :
///  1) groupement morphologique de composantes de texte (niveaux de gris uniquement),
///  2) contours fermés (Canny + dilatation) — proposés en plus, jamais exigés.
/// </summary>
public sealed class ImageProcessingService : IImageProcessingService
{
    private readonly ILogger<ImageProcessingService> _logger;
    public ImageProcessingService(ILogger<ImageProcessingService> logger) => _logger = logger;

    public (int Width, int Height) GetSize(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        return (mat.Width, mat.Height);
    }

    public IReadOnlyList<ImageRect> GenerateCandidates(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        var pageArea = (long)mat.Width * mat.Height;
        var candidates = new List<ImageRect>();

        using var gray = new Mat();
        Cv2.CvtColor(mat, gray, ColorConversionCodes.BGR2GRAY);
        using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
        using var enhanced = new Mat();
        clahe.Apply(gray, enhanced);
        using var blurred = new Mat();
        Cv2.GaussianBlur(enhanced, blurred, new Size(3, 3), 0);

        // 1) Groupement de texte : seuillage adaptatif + fermeture horizontale.
        using var binary = new Mat();
        Cv2.AdaptiveThreshold(blurred, binary, 255, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.BinaryInv, 31, 12);
        using var closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(9, Math.Min(25, mat.Width / 100)), 9));
        using var grouped = new Mat();
        Cv2.MorphologyEx(binary, grouped, MorphTypes.Close, closeKernel);
        AddContours(grouped, pageArea, candidates, minAreaRatio: 0.0002, maxAreaRatio: 0.40, minAspect: 0.3, maxAspect: 12.0);
        _logger.LogDebug("Zones groupe-texte : {Count}", candidates.Count);

        // 2) Contours fermés : un tampon (rond/rectangulaire) propose sa boîte, sans l'imposer.
        using var edges = new Mat();
        Cv2.Canny(blurred, edges, 50, 150);
        using var dilateKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
        using var closed = new Mat();
        Cv2.Dilate(edges, closed, dilateKernel);
        AddContours(closed, pageArea, candidates, minAreaRatio: 0.001, maxAreaRatio: 0.40, minAspect: 0.4, maxAspect: 5.0);
        _logger.LogDebug("Zones après contours fermés : {Count}", candidates.Count);

        // 3) Encres saturées (toute teinte : rouge, bleu...) : isole les tampons colorés des
        //    textes/signatures noirs pour proposer des boîtes resserrées. Stratégie ADDITIVE :
        //    un tampon noir reste candidat via (1) et (2) — la couleur n'est jamais éliminatoire.
        using (var hsv = new Mat())
        {
            Cv2.CvtColor(mat, hsv, ColorConversionCodes.BGR2HSV);
            using var inkMask = new Mat();
            Cv2.InRange(hsv, new Scalar(0, 80, 40), new Scalar(180, 255, 255), inkMask);
            using var inkCloseKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(21, 21));
            using var inkGrouped = new Mat();
            Cv2.MorphologyEx(inkMask, inkGrouped, MorphTypes.Close, inkCloseKernel);
            AddContours(inkGrouped, pageArea, candidates, minAreaRatio: 0.0005, maxAreaRatio: 0.85, minAspect: 0.3, maxAspect: 3.5);
            _logger.LogDebug("Zones après encres saturées : {Count}", candidates.Count);
            // Regroupement large : fusionne les fragments d'un même tampon (cercle + date adjacente).
            using var inkWideKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(51, 51));
            using var inkWide = new Mat();
            Cv2.MorphologyEx(inkMask, inkWide, MorphTypes.Close, inkWideKernel);
            AddContours(inkWide, pageArea, candidates, minAreaRatio: 0.001, maxAreaRatio: 0.40, minAspect: 0.4, maxAspect: 3.0);
            _logger.LogDebug("Zones après encres saturées (large) : {Count}", candidates.Count);
        }

        var result = NonMaxSuppression(candidates, iouThreshold: 0.55);
        _logger.LogDebug("{Count} zones candidates générées (OpenCV).", result.Count);
        return result;
    }

    public byte[] CropWithMargin(byte[] imageBytes, ImageRect rect, double marginRatio = 0.15)
    {
        using var mat = Decode(imageBytes);
        var mx = (int)(rect.Width * marginRatio);
        var my = (int)(rect.Height * marginRatio);
        var x0 = Math.Clamp(rect.X - mx, 0, mat.Width - 1);
        var y0 = Math.Clamp(rect.Y - my, 0, mat.Height - 1);
        var x1 = Math.Clamp(rect.Right + mx, x0 + 1, mat.Width);
        var y1 = Math.Clamp(rect.Bottom + my, y0 + 1, mat.Height);
        var roi = new Rect(x0, y0, x1 - x0, y1 - y0);
        using var crop = new Mat(mat, roi);
        return EncodePng(crop);
    }

    public double ForegroundRatio(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        using var gray = new Mat();
        Cv2.CvtColor(mat, gray, ColorConversionCodes.BGR2GRAY);
        using var bin = new Mat();
        Cv2.Threshold(gray, bin, 0, 255, ThresholdTypes.BinaryInv | ThresholdTypes.Otsu);
        return (double)Cv2.CountNonZero(bin) / Math.Max(1, bin.Width * bin.Height);
    }

    // ---- internes ----

    private static void AddContours(Mat mask, long pageArea, List<ImageRect> candidates,
        double minAreaRatio, double maxAreaRatio, double minAspect, double maxAspect)
    {
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        foreach (var contour in contours)
        {
            var rect = Cv2.BoundingRect(contour);
            var area = (long)rect.Width * rect.Height;
            var ratio = (double)area / Math.Max(1, pageArea);
            if (ratio < minAreaRatio || ratio > maxAreaRatio) continue;
            // Tailles minimales relatives à la page (robuste des crops 200 px aux pages 300 DPI).
            if (rect.Width < Math.Max(40, mask.Width / 50) || rect.Height < Math.Max(20, mask.Height / 100)) continue;
            var aspect = (double)rect.Width / Math.Max(1, rect.Height);
            if (aspect < minAspect || aspect > maxAspect) continue;
            candidates.Add(new ImageRect(rect.X, rect.Y, rect.Width, rect.Height));
        }
    }

    internal static List<ImageRect> NonMaxSuppression(List<ImageRect> rects, double iouThreshold)
    {
        var sorted = rects.OrderByDescending(r => r.Area).ToList();
        var kept = new List<ImageRect>();
        foreach (var r in sorted)
        {
            if (kept.Any(k => IoU(k, r) > iouThreshold)) continue;
            kept.Add(r);
        }
        return kept;
    }

    internal static double IoU(ImageRect a, ImageRect b)
    {
        var x0 = Math.Max(a.X, b.X); var y0 = Math.Max(a.Y, b.Y);
        var x1 = Math.Min(a.Right, b.Right); var y1 = Math.Min(a.Bottom, b.Bottom);
        var inter = (long)Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0);
        var union = a.Area + b.Area - inter;
        return union <= 0 ? 0 : (double)inter / union;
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
