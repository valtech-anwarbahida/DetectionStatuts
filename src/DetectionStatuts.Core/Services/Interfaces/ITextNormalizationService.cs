namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Normalisation de texte OCR (français + arabe) et scores des expressions confirmées du tampon cible :
/// « مقاطعة » (arabe) et « Copie Certifiée conforme à l'originale » (français).
/// L'arabe est délégué à IArabicTextNormalizationService (source unique de vérité).
/// </summary>
public interface ITextNormalizationService
{
    /// <summary>Minuscules, sans accents (NFD), ponctuation -> espaces, espaces compactés.</summary>
    string NormalizeFrench(string? text);
    string NormalizeArabicStrict(string? text);
    string NormalizeArabicSoft(string? text);
    /// <summary>Meilleur score fuzzy (0..1) du mot cible « مقاطعة » dans le texte.</summary>
    double ArabicTargetScore(string? text);
    /// <summary>Score (0..1) de présence de « Copie Certifiée conforme à l'originale » (variantes OCR tolérées).</summary>
    double FrenchCertifiedCopyScore(string? text);
}
