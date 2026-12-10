namespace DetectionStatuts.Core.Models;

/// <summary>
/// Date partielle lue par OCR : mois + année fiables, jour illisible/absent.
/// Ne permet JAMAIS de produire une date complète (le jour ne doit pas être inventé) :
/// sert d'aide à la saisie manuelle et de preuve que la date est bien dans le tampon.
/// </summary>
public sealed class PartialFrenchDateParseResult
{
    public required int Month { get; init; }
    public required int Year { get; init; }
    /// <summary>yyyy-MM</summary>
    public string NormalizedPartial => $"{Year:D4}-{Month:D2}";
    /// <summary>Fragment OCR exactement apparié (nettoyé des espaces multiples).</summary>
    public required string RawMatch { get; init; }
    /// <summary>Confiance heuristique du parsing (0..1) — pas une probabilité statistique.</summary>
    public required double Confidence { get; init; }
    public required bool IsTextualMonth { get; init; }
}
