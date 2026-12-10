namespace DetectionStatuts.Core.Models;

/// <summary>Résultat d'un parsing de date (numérique ou mois textuel français).</summary>
public sealed class FrenchDateParseResult
{
    public required DateOnly Date { get; init; }
    /// <summary>yyyy-MM-dd</summary>
    public string NormalizedDate => Date.ToString("yyyy-MM-dd");
    /// <summary>Fragment OCR exactement apparié (nettoyé des espaces multiples).</summary>
    public required string RawMatch { get; init; }
    /// <summary>Confiance heuristique du parsing (0..1) — pas une probabilité statistique.</summary>
    public required double Confidence { get; init; }
    public required bool IsTextualMonth { get; init; }
}
