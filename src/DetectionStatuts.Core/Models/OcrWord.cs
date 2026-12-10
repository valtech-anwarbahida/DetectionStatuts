namespace DetectionStatuts.Core.Models;

public sealed class OcrWord
{
    public required string Text { get; init; }
    /// <summary>Confiance Tesseract normalisée 0..1.</summary>
    public required double Confidence { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
}
