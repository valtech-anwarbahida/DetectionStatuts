using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Parsing de dates françaises dans un texte OCR : formats numériques et mois textuels
/// (complets/abréviés, ex. « Octo »), avec tolérance bornée aux erreurs OCR sur le mois.
/// Ne produit jamais de date à partir d'un token ambigu (vainqueur unique exigé).
/// </summary>
public interface IFrenchDateParser
{
    bool TryParse(string? text, out FrenchDateParseResult? result);
    IReadOnlyList<FrenchDateParseResult> FindAll(string? text);
    /// <summary>
    /// Dates partielles mois + année (jour illisible) : « Octo 2024 », « 10/2024 »…
    /// Jamais de jour inventé — résultat réservé à l'aide à la saisie manuelle.
    /// </summary>
    bool TryParsePartial(string? text, out PartialFrenchDateParseResult? result);
    IReadOnlyList<PartialFrenchDateParseResult> FindPartials(string? text);
    /// <summary>Le token est-il un mois français (exact ou fuzzy non ambigu) ?</summary>
    bool IsMonthToken(string? token, out int month, out double similarity);
}
