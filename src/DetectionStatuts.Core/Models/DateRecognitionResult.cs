namespace DetectionStatuts.Core.Models;

/// <summary>Résultat de la reconnaissance spécialisée de date dans un crop de tampon.</summary>
public sealed class DateRecognitionResult
{
    public bool Found { get; init; }
    public DateOnly? Date { get; init; }
    /// <summary>yyyy-MM-dd si trouvée, sinon null (jamais inventée).</summary>
    public string? NormalizedDate { get; init; }
    /// <summary>Fragment OCR apparié si trouvée ; sinon meilleure lecture du crop.</summary>
    public required string RawText { get; init; }
    /// <summary>Score heuristique 0..1 (parsing × qualité OCR, accord entre variantes) — pas une probabilité.</summary>
    public required double Confidence { get; init; }
    /// <summary>
    /// Date partielle mois + année lue alors que le jour est illisible (ex. « Octo 2024 »).
    /// <see cref="Found"/> reste false : aucun jour n'est inventé, saisie manuelle guidée.
    /// </summary>
    public bool PartialFound { get; init; }
    public int? PartialMonth { get; init; }
    public int? PartialYear { get; init; }
    /// <summary>yyyy-MM si <see cref="PartialFound"/>, sinon null.</summary>
    public string? PartialDate { get; init; }
    /// <summary>Fragment OCR apparié au mois+année partiels, si applicable.</summary>
    public string? PartialRawText { get; init; }
    /// <summary>Score heuristique 0..1 de la date partielle (accord entre variantes inclus).</summary>
    public double PartialConfidence { get; init; }
    /// <summary>Rotation appliquée à l'image pour cette lecture (degrés OpenCV).</summary>
    public double? AngleApplied { get; init; }
    /// <summary>Configuration gagnante (langue/PSM/variante), pour audit.</summary>
    public string? OcrConfig { get; init; }
    /// <summary>Zone de date dans l'image tournée utilisée pour la lecture gagnante.</summary>
    public ImageRect? RegionRect { get; init; }
    /// <summary>Image de la zone de date (tournée, variante gagnante) pour visualisation frontend.</summary>
    public byte[]? RegionCropBytes { get; init; }
}
