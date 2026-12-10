using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Règle métier fondamentale : sélectionne la DERNIÈRE page du PDF et la rend en image.
/// Aucun autre service ne doit recevoir une autre page.
/// </summary>
public interface ILastPageProcessingService
{
    Task<LastPageImage> ProcessAsync(byte[] pdfBytes, CancellationToken cancellationToken = default);
}
