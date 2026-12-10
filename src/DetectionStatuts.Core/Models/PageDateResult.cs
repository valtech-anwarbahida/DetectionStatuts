namespace DetectionStatuts.Core.Models;

/// <summary>
/// Date du document lue au niveau de la PAGE (et non d'un crop de tampon) :
/// typiquement la mention « Fait à …, le 14 Juin 2023 » ou un tampon dateur
/// « JUIN 2023 ». Sert de repli lorsque le tampon identifié ne porte aucune date.
/// Aucune date n'est inventée : plusieurs dates distinctes sans mention « Fait à … »
/// = résultat non concluant (revue manuelle).
/// </summary>
public sealed class PageDateResult
{
    public bool Found { get; init; }
    public DateOnly? Date { get; init; }
    /// <summary>yyyy-MM-dd si <see cref="Found"/>, sinon null.</summary>
    public string? NormalizedDate { get; init; }
    /// <summary>Score heuristique 0..1 (parsing × qualité OCR × force de la source).</summary>
    public double Confidence { get; init; }
    /// <summary>Origine lisible de la date (ex. « Fait à … le … », « date sur la page »).</summary>
    public string? Source { get; init; }
    /// <summary>Fragment OCR retenu (mention de date), pour audit.</summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>Mois + année lisibles (jour absent/illisible) — jamais converti en date complète.</summary>
    public bool PartialFound { get; init; }
    public int? PartialMonth { get; init; }
    public int? PartialYear { get; init; }
    /// <summary>yyyy-MM si <see cref="PartialFound"/>, sinon null.</summary>
    public string? PartialDate { get; init; }
    public string? PartialRawText { get; init; }
    public double PartialConfidence { get; init; }
}
