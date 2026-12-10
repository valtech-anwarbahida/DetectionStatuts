namespace DetectionStatuts.Core.Models;

public sealed class DateExtractionResult
{
    public bool Found { get; init; }
    public DateOnly? Date { get; init; }
    /// <summary>Date normalisée yyyy-MM-dd, null si non trouvée (jamais inventée).</summary>
    public string? NormalizedDate { get; init; }
    /// <summary>Texte brut OCR dont est issue la date retenue (ou texte source si échec).</summary>
    public required string RawText { get; init; }
    /// <summary>Confiance 0..1 issue du vote entre variantes OCR.</summary>
    public required double Confidence { get; init; }
    /// <summary>Toutes les dates candidates distinctes rencontrées (yyyy-MM-dd).</summary>
    public IReadOnlyList<string> CandidateDates { get; init; } = Array.Empty<string>();
}
