using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>OCR Tesseract (arabe + français), avec boîtes et confiances par mot.</summary>
public interface IOcrService
{
    /// <param name="languages">Ex. "ara", "fra", "ara+fra".</param>
    /// <param name="pageSegMode">"11" SparseText (défaut), "6" SingleBlock, "3" Auto.</param>
    OcrResult Recognize(byte[] imageBytes, string languages, string pageSegMode = "11");
}
