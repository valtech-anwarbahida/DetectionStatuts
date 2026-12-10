using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>Détection et classement des zones tampons sur l'image de la dernière page.
/// Le critère principal est la présence de « مقاطعة » (normalisée/fuzzy), jamais la couleur ou la forme.</summary>
public interface IStampDetectionService
{
    Task<IReadOnlyList<StampCandidate>> DetectAsync(byte[] lastPagePngBytes, int pageNumber, CancellationToken cancellationToken = default);
}
