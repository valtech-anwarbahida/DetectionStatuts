using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Détection/correction d'orientation des textes de tampons : horizontaux, inclinés (skew),
/// tournés à 90/180/270°, et textes courbés suivant la circonférence d'un tampon rond.
/// Ne repose pas sur la détection d'orientation de Tesseract (zones petites, peu de texte) :
/// estimation par profil de projection + recherche multi-orientations côté détection.
/// </summary>
public interface IImageOrientationService
{
    /// <summary>
    /// Angle d'inclinaison estimé du texte (degrés, convention image y-vers-le-bas :
    /// un texte qui monte vers la droite donne un angle négatif). Recherche par profil de
    /// projection dans [-35°, +35°] ; la correction à appliquer est une rotation de cette valeur.
    /// </summary>
    double EstimateSkewAngle(byte[] imageBytes);

    /// <summary>Rotation d'angleDeg (positif = antihoraire visuel, convention OpenCV) avec
    /// expansion du canevas : aucun caractère n'est coupé, fond blanc.</summary>
    byte[] Rotate(byte[] imageBytes, double angleDegrees);

    /// <summary>Redresse l'inclinaison estimée (rotation inverse de l'angle estimé, canevas expansé).
    /// Retourne l'image inchangée si l'angle estimé est négligeable (&lt; 0.5°).</summary>
    byte[] Deskew(byte[] imageBytes);

    /// <summary>Détecte le cercle dominant d'un crop (HoughCircles, repli contour circulaire), sinon null.</summary>
    DetectedCircle? DetectCircle(byte[] imageBytes);

    /// <summary>Tous les cercles détectés (Hough multi-cercles, triés par rayon décroissant, max 4 ;
    /// repli contour = liste à un élément) — utile pour effacer les anneaux concentriques d'un tampon.</summary>
    IReadOnlyList<DetectedCircle> DetectCircles(byte[] imageBytes);

    /// <summary>
    /// Dépliage polaire : transforme l'anneau de texte circulaire (entre innerRatio×R et outerRatio×R)
    /// en bande horizontale lisible par OCR (remap : x = angle balayant le cercle dans le sens horaire
    /// visuel depuis le haut, y = rayon). Grayscale + CLAHE appliqués avant projection.
    /// </summary>
    byte[] PolarUnwrap(byte[] imageBytes, DetectedCircle circle, double innerRatio = 0.60, double outerRatio = 0.98);

    /// <summary>Variantes polaires prêtes pour OCR (2 bandes radiales × sens de lecture direct/inversé),
    /// si un cercle est détecté ; liste vide sinon. À n'utiliser que si pertinent (score faible après orientations).</summary>
    IReadOnlyList<PolarUnwrapResult> GeneratePolarVariants(byte[] imageBytes);
}
