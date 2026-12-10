using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Préparation d'image pour OCR : plusieurs techniques testables (grayscale/CLAHE, seuillages
/// adaptatif/Otsu, sharpening, denoising, isolation d'encre saturée, redressements via
/// IImageOrientationService). Les variantes sont comparées par l'OCR : aucune transformation
/// n'est imposée systématiquement si elle dégrade l'image.
/// </summary>
public interface IOcrPreprocessingService
{
    /// <summary>Variantes nommées : gray, binary (Otsu), adaptive, sharpen, denoise, ink,
    /// deskew (redressé), rot:{degrés} (rotation expandée).</summary>
    byte[] PrepareForOcr(byte[] imageBytes, string variant);
    /// <summary>Jeu de variantes usuelles (gray, sharpen, binary, adaptive, denoise, ink) pour un crop.</summary>
    IReadOnlyList<OcrImageVariant> PrepareVariants(byte[] imageBytes);
    /// <summary>Encre saturée isolée en noir sur blanc (tampons colorés), traits épaissis.</summary>
    byte[] IsolateSaturatedInk(byte[] imageBytes, int saturationThreshold = 35);
}
