namespace DetectionStatuts.Core.Models;

/// <summary>Candidate zone détectée sur la dernière page (résultat du pipeline, pas l'entité EF).</summary>
public sealed class StampCandidate
{
    public required ImageRect Bounds { get; init; }
    /// <summary>Score composite 0..1 (voir StampDetectionService).</summary>
    public required double Confidence { get; init; }
    /// <summary>Meilleure correspondance « مقاطعة » normalisée/fuzzy, 0..1.</summary>
    public required double KeywordScore { get; init; }
    public required string DetectedText { get; init; }
    public bool IsTarget { get; set; }
    /// <summary>Image recadrée du candidat (PNG), pour affichage/audit. Non persistée telle quelle en base.</summary>
    public byte[]? CropPngBytes { get; init; }
    /// <summary>Textes OCR des différentes variantes de prétraitement (vote pour la date).</summary>
    public IReadOnlyList<string> OcrTexts { get; init; } = Array.Empty<string>();
    /// <summary>Résultats OCR structurés des variantes (confiances incluses, pour le vote de date).</summary>
    public IReadOnlyList<OcrResult> OcrResults { get; init; } = Array.Empty<OcrResult>();
    /// <summary>Détail du calcul du score (JSON), conservé pour audit et calibrage.</summary>
    public string? ScoringDetails { get; init; }
}
