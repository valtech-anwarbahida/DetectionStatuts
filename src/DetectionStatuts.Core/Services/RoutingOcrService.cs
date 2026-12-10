using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Route les lectures OCR selon la langue demandée :
///  - PaddleOCR pour le latin (français, chiffres) : modèles PP-OCR embarqués, souvent
///    plus précis que Tesseract sur le texte imprimé ;
///  - Tesseract dès que l'arabe est demandé : les modèles Paddle fournis ne couvrent
///    pas l'arabe (indispensable pour « مقاطعة »).
/// Aucune lecture n'est inventée : chaque moteur retourne son propre résultat.
/// </summary>
public sealed class RoutingOcrService : IOcrService
{
    private readonly IOcrService _tesseract;
    private readonly IOcrService _paddle;

    public RoutingOcrService(IOcrService tesseract, IOcrService paddle)
    {
        _tesseract = tesseract;
        _paddle = paddle;
    }

    public OcrResult Recognize(byte[] imageBytes, string languages, string pageSegMode = "11")
        => languages.Contains("ara", StringComparison.OrdinalIgnoreCase)
            ? _tesseract.Recognize(imageBytes, languages, pageSegMode)
            : _paddle.Recognize(imageBytes, languages, pageSegMode);
}
