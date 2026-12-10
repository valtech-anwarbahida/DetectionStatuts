using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Orientation des textes de tampons (OpenCV) :
/// - inclinaison (skew) estimée par profil de projection (recherche de l'angle qui maximise
///   la netteté des lignes) — indépendante de l'OSD Tesseract, adaptée aux petits crops ;
/// - rotations avec expansion du canevas (aucun caractère coupé) ;
/// - détection de cercle (Hough + repli contour) et dépliage polaire des textes circulaires
///   (remap : angle balayé depuis le haut, sens horaire visuel, bandes radiales autour du centre).
/// </summary>
public sealed class ImageOrientationService : IImageOrientationService
{
    private readonly ILogger<ImageOrientationService> _logger;
    public ImageOrientationService(ILogger<ImageOrientationService> logger) => _logger = logger;

    public double EstimateSkewAngle(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        using var gray = ToEnhancedGray(mat);
        using var binary = new Mat();
        Cv2.AdaptiveThreshold(gray, binary, 255, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.BinaryInv, 31, 12);
        // Recherche sur image réduite (max 800 px) : l'angle est invariant par scaling,
        // la recherche par projection devient ~10x plus rapide sur les gros crops.
        Mat working = binary;
        Mat? resized = null;
        if (binary.Width > 800)
        {
            resized = new Mat();
            var scale = 800.0 / binary.Width;
            Cv2.Resize(binary, resized, new Size(800, (int)(binary.Height * scale)), interpolation: InterpolationFlags.Linear);
            working = resized;
        }
        const double searchMin = -35, searchMax = 35;
        var bestAngle = 0.0;
        var bestScore = double.NegativeInfinity;
        for (var angle = searchMin; angle <= searchMax; angle += 1.0)
        {
            var score = ProjectionSharpness(working, angle);
            if (score > bestScore)
            {
                bestScore = score;
                bestAngle = angle;
            }
        }
        resized?.Dispose();
        _logger.LogDebug("Skew estimé : {Angle}° (score={Score:F1}).", bestAngle, bestScore);
        return bestAngle;
    }

    /// <summary>Netteté des projections horizontales après rotation d'essai (canevas expansé
    /// pour ne rien clipper, centre de l'image). Métrique = concentration Σlignes²/(Σlignes)²,
    /// invariante à la quantité d'encre : maximale quand le texte est redevenu horizontal.</summary>
    private static double ProjectionSharpness(Mat binary, double trialAngleDegrees)
    {
        using var rot = RotateMat(binary, trialAngleDegrees, expand: true, borderValue: new Scalar(0));
        var marginX = rot.Width / 8;
        var marginY = rot.Height / 8;
        var roi = new Rect(marginX, marginY,
            Math.Max(1, rot.Width - 2 * marginX), Math.Max(1, rot.Height - 2 * marginY));
        using var crop = new Mat(rot, roi);
        using var rowSums = new Mat();
        // ReduceDimension.Column = somme par ligne (résultat Nx1) : profil horizontal des lignes de texte.
        Cv2.Reduce(crop, rowSums, ReduceDimension.Column, ReduceTypes.Sum, (int)MatType.CV_32FC1);
        double sum = 0, sumSq = 0;
        for (var i = 0; i < rowSums.Rows; i++)
        {
            var v = (double)rowSums.At<float>(i, 0);
            sum += v;
            sumSq += v * v;
        }
        return sum <= 0 ? 0 : sumSq / (sum * sum);
    }

    public byte[] Rotate(byte[] imageBytes, double angleDegrees)
    {
        using var mat = Decode(imageBytes);
        return EncodePng(RotateMat(mat, angleDegrees, expand: true));
    }

    public byte[] Deskew(byte[] imageBytes)
    {
        var correction = EstimateSkewAngle(imageBytes);
        if (Math.Abs(correction) < 0.5) return imageBytes;
        return Rotate(imageBytes, correction);
    }

    public DetectedCircle? DetectCircle(byte[] imageBytes)
        => DetectCircles(imageBytes).FirstOrDefault();

    public IReadOnlyList<DetectedCircle> DetectCircles(byte[] imageBytes)
    {
        using var mat = Decode(imageBytes);
        using var grayFull = new Mat();
        Cv2.CvtColor(mat, grayFull, ColorConversionCodes.BGR2GRAY);
        // Hough/contours sur version réduite (max 800 px) : ~10x plus rapide, coordonnées repositionnées.
        var scale = grayFull.Width > 800 ? 800.0 / grayFull.Width : 1.0;
        using var gray = new Mat();
        if (scale < 1.0)
            Cv2.Resize(grayFull, gray, new Size(800, (int)(grayFull.Height * scale)), interpolation: InterpolationFlags.Area);
        else
            grayFull.CopyTo(gray);
        using var blurred = new Mat();
        Cv2.MedianBlur(gray, blurred, 5);
        var minDim = Math.Min(gray.Width, gray.Height);
        // minDist faible (20 px) : indispensable pour détecter les anneaux CONCENTRIQUES d'un tampon.
        foreach (var param2 in new[] { 45.0, 32.0, 24.0 })
        {
            var circles = Cv2.HoughCircles(blurred, HoughModes.Gradient,
                dp: 1.2, minDist: 20,
                param1: 100, param2: param2,
                minRadius: Math.Max(15, minDim / 10), maxRadius: Math.Max(20, minDim / 2));
            if (circles is { Length: > 0 })
            {
                var deduped = new List<DetectedCircle>();
                foreach (var c in circles.OrderByDescending(c => c.Radius))
                {
                    var candidate = new DetectedCircle
                    {
                        CenterX = c.Center.X / scale,
                        CenterY = c.Center.Y / scale,
                        Radius = c.Radius / scale,
                    };
                    if (deduped.Any(d => Math.Abs(d.CenterX - candidate.CenterX) < 12
                                      && Math.Abs(d.CenterY - candidate.CenterY) < 12
                                      && Math.Abs(d.Radius - candidate.Radius) < 12)) continue;
                    deduped.Add(candidate);
                    if (deduped.Count >= 4) break;
                }
                _logger.LogDebug("{Count} cercle(s) Hough détecté(s) (param2={P}).", deduped.Count, param2);
                return deduped;
            }
        }
        // Repli : contour quasi circulaire de plus grande surface.
        using var binary = new Mat();
        Cv2.Threshold(gray, binary, 0, 255, ThresholdTypes.BinaryInv | ThresholdTypes.Otsu);
        Cv2.FindContours(binary, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        DetectedCircle? best = null;
        var bestArea = 0.0;
        foreach (var contour in contours)
        {
            var area = Cv2.ContourArea(contour);
            var perimeter = Cv2.ArcLength(contour, true);
            if (perimeter <= 0 || area < bestArea) continue;
            var circularity = 4 * Math.PI * area / (perimeter * perimeter);
            var rect = Cv2.BoundingRect(contour);
            var aspect = (double)rect.Width / Math.Max(1, rect.Height);
            if (circularity < 0.55 || aspect is < 0.65 or > 1.5) continue;
            bestArea = area;
            best = new DetectedCircle
            {
                CenterX = (rect.X + rect.Width / 2.0) / scale,
                CenterY = (rect.Y + rect.Height / 2.0) / scale,
                Radius = (rect.Width + rect.Height) / 4.0 / scale,
            };
        }
        if (best is not null)
            _logger.LogDebug("Cercle contour : centre=({X:F0},{Y:F0}) r={R:F0}.", best.CenterX, best.CenterY, best.Radius);
        return best is null ? Array.Empty<DetectedCircle>() : new[] { best };
    }

    public byte[] PolarUnwrap(byte[] imageBytes, DetectedCircle circle, double innerRatio = 0.60, double outerRatio = 0.98)
    {
        using var mat = Decode(imageBytes);
        using var gray = ToEnhancedGray(mat);
        return EncodePng(PolarUnwrapMat(gray, circle, innerRatio, outerRatio));
    }

    public IReadOnlyList<PolarUnwrapResult> GeneratePolarVariants(byte[] imageBytes)
    {
        var circle = DetectCircle(imageBytes);
        if (circle is null)
        {
            _logger.LogDebug("Aucun cercle détecté : pas de variante polaire.");
            return Array.Empty<PolarUnwrapResult>();
        }
        using var mat = Decode(imageBytes);
        using var gray = ToEnhancedGray(mat);
        var results = new List<PolarUnwrapResult>();
        var bands = new[] { ("a", 0.58, 0.98), ("b", 0.70, 1.00) };
        foreach (var (suffix, inner, outer) in bands)
        {
            using var polar = PolarUnwrapMat(gray, circle, inner, outer);
            results.Add(new PolarUnwrapResult { Name = $"polar-{suffix}", ImageBytes = EncodePng(polar) });
            using var flipped = new Mat();
            Cv2.Flip(polar, flipped, FlipMode.Y); // miroir horizontal : sens de lecture inverse (arabe bas d'arc)
            results.Add(new PolarUnwrapResult { Name = $"polar-{suffix}-flip", ImageBytes = EncodePng(flipped) });
        }
        _logger.LogDebug("{Count} variantes polaires générées (cercle r={R:F0}).", results.Count, circle.Radius);
        return results;
    }

    /// <summary>Remap polaire : destination x = angle (balayage horaire visuel depuis le haut),
    /// y = rayon dans [innerRatio×R, outerRatio×R].</summary>
    private static Mat PolarUnwrapMat(Mat gray, DetectedCircle circle, double innerRatio, double outerRatio)
    {
        const int width = 1536, height = 180;
        var innerR = circle.Radius * innerRatio;
        var outerR = circle.Radius * outerRatio;
        using var mapX = new Mat(height, width, MatType.CV_32FC1);
        using var mapY = new Mat(height, width, MatType.CV_32FC1);
        for (var y = 0; y < height; y++)
        {
            // Rayon décroissant avec y : la tête des caractères (vers l'extérieur du cercle)
            // se retrouve en haut de l'image dépliée -> texte à l'endroit.
            var r = outerR - (outerR - innerR) * y / (height - 1);
            for (var x = 0; x < width; x++)
            {
                var theta = -Math.PI / 2 + 2 * Math.PI * x / (width - 1);
                mapX.Set(y, x, (float)(circle.CenterX + r * Math.Cos(theta)));
                mapY.Set(y, x, (float)(circle.CenterY + r * Math.Sin(theta)));
            }
        }
        var dst = new Mat();
        Cv2.Remap(gray, dst, mapX, mapY, InterpolationFlags.Linear, BorderTypes.Constant, new Scalar(255));
        return dst;
    }

    /// <summary>Rotation avec canevas expansé (aucun caractère coupé), fond blanc.</summary>
    private static Mat RotateMat(Mat src, double angleDegrees, bool expand, Scalar? borderValue = null)
    {
        var center = new Point2f(src.Width / 2f, src.Height / 2f);
        using var matrix = Cv2.GetRotationMatrix2D(center, angleDegrees, 1.0);
        int newWidth = src.Width, newHeight = src.Height;
        if (expand)
        {
            var rad = Math.Abs(angleDegrees) % 360 * Math.PI / 180;
            var cos = Math.Abs(Math.Cos(rad));
            var sin = Math.Abs(Math.Sin(rad));
            newWidth = (int)Math.Ceiling(src.Width * cos + src.Height * sin);
            newHeight = (int)Math.Ceiling(src.Width * sin + src.Height * cos);
            matrix.Set(0, 2, matrix.At<double>(0, 2) + (newWidth - src.Width) / 2.0);
            matrix.Set(1, 2, matrix.At<double>(1, 2) + (newHeight - src.Height) / 2.0);
        }
        var dst = new Mat();
        Cv2.WarpAffine(src, dst, matrix, new Size(newWidth, newHeight),
            InterpolationFlags.Linear, BorderTypes.Constant, borderValue ?? new Scalar(255, 255, 255));
        return dst;
    }

    private static Mat ToEnhancedGray(Mat color)
    {
        var gray = new Mat();
        if (color.Channels() == 1) color.CopyTo(gray);
        else Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
        using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
        var enhanced = new Mat();
        clahe.Apply(gray, enhanced);
        gray.Dispose();
        return enhanced;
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
