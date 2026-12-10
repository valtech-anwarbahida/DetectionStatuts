using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Localise les zones susceptibles de contenir une date dans un crop OCRisé
/// (mots année/mois/jour proches sur la même ligne, ou token date numérique complet).
/// L'OCR est ensuite relancé sur chaque zone resserrée (PSM ligne/mot).
/// </summary>
public interface IDateRegionDetectionService
{
    IReadOnlyList<ImageRect> FindDateRegions(OcrResult ocr, int imageWidth, int imageHeight);
}
