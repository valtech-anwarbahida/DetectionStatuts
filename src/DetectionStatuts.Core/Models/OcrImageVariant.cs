namespace DetectionStatuts.Core.Models;

/// <summary>Variante prétraitée d'une image pour OCR (nom + PNG).</summary>
public sealed class OcrImageVariant
{
    public required string Name { get; init; }
    public required byte[] ImageBytes { get; init; }
}
