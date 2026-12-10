namespace DetectionStatuts.Core.Models;

/// <summary>
/// Réponse structurée du modèle Vision pour la date du tampon de la commune.
/// <see cref="NormalizedDate"/> n'est rempli que si la date annoncée est une date
/// calendaire réelle (jamais devinée).
/// </summary>
public sealed class VisionDateResult
{
    public bool CommuneStampDetected { get; init; }
    public bool DateDetected { get; init; }
    /// <summary>Texte lu par le modèle (ex. « 28 Octo 2024 »).</summary>
    public string? DateText { get; init; }
    /// <summary>Date normalisée yyyy-MM-dd, validée ; null si non lisible ou invalide.</summary>
    public string? NormalizedDate { get; init; }
    public double Confidence { get; init; }
    public string? Evidence { get; init; }
}
