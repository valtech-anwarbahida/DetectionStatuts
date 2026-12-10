namespace DetectionStatuts.Core.Models;

/// <summary>Cercle détecté dans un crop de tampon (bordure de tampon rond), pour dépliage polaire.</summary>
public sealed class DetectedCircle
{
    public double CenterX { get; init; }
    public double CenterY { get; init; }
    public double Radius { get; init; }
}
