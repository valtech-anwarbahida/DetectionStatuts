namespace DetectionStatuts.Core.Models;

public sealed class RenderedPage
{
    public required byte[] PngBytes { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
}
