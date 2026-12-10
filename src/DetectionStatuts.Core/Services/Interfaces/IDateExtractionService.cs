using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>Extraction de la date dans la zone du tampon cible uniquement.
/// Ne retourne jamais une date inventée : échec = Found=false (revue manuelle côté appelant).</summary>
public interface IDateExtractionService
{
    DateExtractionResult Extract(string? ocrText);
    /// <summary>Vote pondéré entre les variantes OCR d'un même crop.</summary>
    DateExtractionResult ExtractFromTexts(IReadOnlyList<OcrResult> ocrResults);
    /// <summary>
    /// Index (dans la liste fournie, déjà classée par confiance de tampon décroissante)
    /// de la date à sélectionner par défaut : confiance d'extraction maximale,
    /// premier en cas d'égalité. -1 si la liste est vide.
    /// </summary>
    int SelectDefaultIndex(IReadOnlyList<DateExtractionResult> dateResults);
}
