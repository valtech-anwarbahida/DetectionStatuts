namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>Normalisation du texte arabe OCR et recherche approximative du mot cible « مقاطعة ».</summary>
public interface IArabicTextNormalizationService
{
    string TargetWord { get; }
    /// <summary>Niveau strict : NFC, suppression tatweel/diacritiques, unification des alifs.</summary>
    string NormalizeStrict(string? text);
    /// <summary>Niveau souple : strict + ة→ه, ى→ي, ؤ→و, ئ→ي (confusions OCR fréquentes des tampons).</summary>
    string NormalizeSoft(string? text);
    /// <summary>Meilleur ratio de similarité (0..1) entre un mot du texte et la cible « مقاطعة ».</summary>
    double BestMatchScore(string? text);
    bool ContainsTarget(string? text, double threshold = 0.72);
}
