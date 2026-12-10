namespace DetectionStatuts.Core.Models;

public sealed class OcrResult
{
    public required string Text { get; init; }
    public IReadOnlyList<OcrWord> Words { get; init; } = Array.Empty<OcrWord>();
    /// <summary>Confiance moyenne des mots, 0..1 (0 si aucun mot).</summary>
    public required double MeanConfidence { get; init; }
    public required string Language { get; init; }
}
