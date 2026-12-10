namespace DetectionStatuts.Core.Models;

/// <summary>Image issue d'un dépliage polaire (texte circulaire redressé), prête pour OCR.</summary>
public sealed class PolarUnwrapResult
{
    public required string Name { get; init; }
    public required byte[] ImageBytes { get; init; }
}
