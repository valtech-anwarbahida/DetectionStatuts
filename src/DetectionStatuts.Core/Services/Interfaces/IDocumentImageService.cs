using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Images documentaires haute résolution : rendu de la dernière page à la résolution demandée
/// (ex. 400 DPI pour l'extraction de date) et recadrage de zones détectées à 300 DPI
/// vers cette résolution (jamais d'agrandissement d'une petite capture comme source de vérité).
/// </summary>
public interface IDocumentImageService
{
    LastPageImage RenderLastPage(byte[] pdfBytes, int dpi);
    /// <summary>Rend directement la région du tampon à targetDpi depuis le PDF
    /// (bounds Pdfium en points 72 DPI) — bien plus rapide qu'un rendu pleine page 400 DPI puis recadrage.</summary>
    byte[] RenderRegion(byte[] pdfBytes, ImageRect rectInSourceDpiCoords, int sourceDpi, int targetDpi);
    byte[] CropRegion(byte[] pageBytes, ImageRect rect);
    ImageRect ScaleRect(ImageRect rect, double factor);
}
