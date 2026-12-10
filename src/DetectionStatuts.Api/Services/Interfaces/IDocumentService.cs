using DetectionStatuts.Api.DTOs;
using DetectionStatuts.Api.Models;

namespace DetectionStatuts.Api.Services.Interfaces;

/// <summary>Orchestration persistance + pipeline Core (dernière page uniquement).</summary>
public interface IDocumentService
{
    Task<Document> UploadAsync(string originalFileName, byte[] pdfBytes, CancellationToken cancellationToken = default);
    /// <summary>Traite le document ; retourne l'entité mise à jour (statut explicite même sans cible/date).</summary>
    /// <param name="force">true = recalcul complet même si le document n'a pas changé.</param>
    Task<Document?> ProcessAsync(int documentId, bool force = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Document>> ListAsync(CancellationToken cancellationToken = default);
    Task<Document?> GetAsync(int documentId, bool includeResults = true, CancellationToken cancellationToken = default);
    Task<ExtractedDate?> ValidateAsync(int resultId, bool isValidated, DateOnly? correctedDate, CancellationToken cancellationToken = default);
    /// <summary>
    /// Sélection manuelle d'un tampon candidat (« Valider ») + extraction OCR de sa date uniquement,
    /// sans relancer la détection. Null si le document est introuvable ou si le tampon
    /// n'appartient pas à ce document.
    /// </summary>
    Task<StampValidationResultDto?> ValidateStampAsync(int documentId, int stampId, CancellationToken cancellationToken = default);
    /// <summary>Lit la date visible dans le tampon (sans repli page), sans modifier la sélection.</summary>
    Task<StampValidationResultDto?> PreviewStampDateAsync(int documentId, int stampId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int documentId, CancellationToken cancellationToken = default);
    /// <summary>Chemin absolu de l'image de la dernière page (ouk : usage contrôleur uniquement, jamais exposé en DTO).</summary>
    Task<string?> GetLastPageImagePathAsync(int documentId, CancellationToken cancellationToken = default);
    Task<string?> GetStampCropPathAsync(int documentId, int stampId, CancellationToken cancellationToken = default);
    /// <summary>Chemin du crop de la zone de date détectée (redressée), si disponible.</summary>
    Task<string?> GetDateCropPathAsync(int documentId, int dateId, CancellationToken cancellationToken = default);
}
