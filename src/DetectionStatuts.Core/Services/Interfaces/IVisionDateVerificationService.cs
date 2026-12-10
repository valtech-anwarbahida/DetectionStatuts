using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Vérification Vision (Groq) de la date du tampon de la commune, en complément de l'OCR.
/// Jamais une source primaire : utilisée seulement quand l'OCR ne lit pas de date complète.
/// </summary>
public interface IVisionDateVerificationService
{
    /// <summary>Vrai si une clé API est disponible et la vérification activée.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Analyse le crop du tampon et retourne la date lue par le modèle, ou null si
    /// indisponible/illisible/erreur. Ne lève jamais pour une erreur réseau.
    /// </summary>
    Task<VisionDateResult?> VerifyStampDateAsync(
        byte[] stampCropPng, string? ocrHint, CancellationToken cancellationToken = default);
}
