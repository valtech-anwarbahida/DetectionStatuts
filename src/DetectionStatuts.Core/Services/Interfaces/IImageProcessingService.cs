using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>Prétraitement OpenCV et génération de zones candidates.
/// La couleur et la forme ne sont jamais des critères éliminatoires.</summary>
public interface IImageProcessingService
{
    /// <summary>Dimensions (largeur, hauteur) d'une image encodée.</summary>
    (int Width, int Height) GetSize(byte[] imageBytes);
    /// <summary>Zones susceptibles de contenir un tampon (groupement de texte + contours fermés).</summary>
    IReadOnlyList<ImageRect> GenerateCandidates(byte[] imageBytes);
    byte[] CropWithMargin(byte[] imageBytes, ImageRect rect, double marginRatio = 0.15);
    // La préparation pour OCR (variantes, orientations) est dans IOcrPreprocessingService
    // et IImageOrientationService : séparation des responsabilités.
    /// <summary>Fraction de pixels "encre" (0..1) — signal visuel faible de "stampness".</summary>
    double ForegroundRatio(byte[] imageBytes);
}
