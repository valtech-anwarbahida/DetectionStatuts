namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Orientation de la zone de date dans un crop de tampon : estimation de l'angle des lignes
/// de texte (profil de projection sur l'encre isolée si elle est présente, sinon sur le gris)
/// et génération des angles candidats à tester par OCR (estimation ±12°, 0°).
/// Convention : les angles retournés sont des rotations OpenCV à appliquer (positif = horaire visuel).
/// </summary>
public interface IDateOrientationService
{
    double EstimateDateAngle(byte[] stampCropBytes);
    IReadOnlyList<double> CandidateAngles(byte[] stampCropBytes);
}
