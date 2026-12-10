using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Estime l'inclinaison des lignes de texte du crop via IImageOrientationService,
/// de préférence sur l'encre saturée isolée (les tampons colorés inclinés y sont dominants),
/// sinon sur le crop grisé. Délègue rotations/projection à ImageOrientationService.
/// </summary>
public sealed class DateOrientationService : IDateOrientationService
{
    private readonly IOcrPreprocessingService _preprocessing;
    private readonly IImageOrientationService _orientation;
    private readonly IImageProcessingService _images;
    private readonly ILogger<DateOrientationService> _logger;

    public DateOrientationService(
        IOcrPreprocessingService preprocessing,
        IImageOrientationService orientation,
        IImageProcessingService images,
        ILogger<DateOrientationService> logger)
    {
        _preprocessing = preprocessing; _orientation = orientation; _images = images; _logger = logger;
    }

    public double EstimateDateAngle(byte[] stampCropBytes)
    {
        try
        {
            var ink = _preprocessing.IsolateSaturatedInk(stampCropBytes);
            if (_images.ForegroundRatio(ink) > 0.005)
            {
                var fromInk = _orientation.EstimateSkewAngle(ink);
                _logger.LogDebug("Angle date (encre) : {Angle}°", fromInk);
                return fromInk;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Estimation d'angle sur encre échouée, repli sur le crop.");
        }
        var fromGray = _orientation.EstimateSkewAngle(stampCropBytes);
        _logger.LogDebug("Angle date (gris) : {Angle}°", fromGray);
        return fromGray;
    }

    public IReadOnlyList<double> CandidateAngles(byte[] stampCropBytes)
    {
        var estimated = EstimateDateAngle(stampCropBytes);
        var candidates = new List<double>();
        // Inclinaison estimée ±12°, horizontale, ET orientations cardinales : le profil de
        // projection est aveugle à 90/180/270° (texte vertical ou inversé tête en bas),
        // ces angles doivent donc être essayés dès le premier tour, pas en repli tardif.
        foreach (var angle in new[] { estimated, estimated - 12, estimated + 12, 0.0, 180.0, 90.0, -90.0 })
        {
            var normalized = NormalizeAngle(angle);
            if (candidates.Any(a => Math.Abs(a - normalized) < 3)) continue;
            candidates.Add(normalized);
        }
        return candidates;
    }

    private static double NormalizeAngle(double angle)
    {
        while (angle > 180) angle -= 360;
        while (angle < -180) angle += 360;
        return angle;
    }
}
