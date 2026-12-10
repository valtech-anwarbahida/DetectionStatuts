namespace DetectionStatuts.Core.Models;

/// <summary>Rectangle image indépendant d'OpenCV (coordonnées en pixels de l'image rendue).</summary>
public readonly record struct ImageRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public long Area => (long)Width * Height;
}
