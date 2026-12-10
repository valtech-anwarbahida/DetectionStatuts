namespace DetectionStatuts.Core.Models;

/// <summary>Image rendue de la dernière page + métadonnées de page.</summary>
public sealed class LastPageImage
{
    public required byte[] PngBytes { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int TotalPages { get; init; }
    /// <summary>Numéro de page analysé (1-based). Toujours égal à TotalPages.</summary>
    public required int PageNumber { get; init; }
}
