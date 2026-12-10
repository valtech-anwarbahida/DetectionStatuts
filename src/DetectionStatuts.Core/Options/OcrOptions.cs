namespace DetectionStatuts.Core.Options;

public sealed class OcrOptions
{
    public const string SectionName = "Ocr";
    /// <summary>Chemin du dossier tessdata (ara.traineddata / fra.traineddata).
    /// Vide = résolution automatique (env TESSDATA_PREFIX, dossier tessdata de l'application,
    /// puis remontée des dossiers parents à la recherche d'un dossier tessdata du dépôt).</summary>
    public string TessDataPath { get; set; } = string.Empty;
    /// <summary>Langues par défaut pour l'OCR pleine page.</summary>
    public string DefaultLanguages { get; set; } = "ara+fra";
    /// <summary>Nombre maximal de zones candidates OCRisées en détail.</summary>
    public int MaxCandidates { get; set; } = 8;
    /// <summary>Seuil de confiance composite en dessous duquel la date part en revue manuelle.</summary>
    public double ManualReviewConfidenceThreshold { get; set; } = 0.65;
}
