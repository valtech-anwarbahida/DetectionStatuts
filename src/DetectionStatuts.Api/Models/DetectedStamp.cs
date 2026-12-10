using System.ComponentModel.DataAnnotations;

namespace DetectionStatuts.Api.Models;

/// <summary>Entité EF — une zone candidate détectée sur la dernière page (toutes sont conservées, classées).</summary>
public sealed class DetectedStamp
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;

    public int PageNumber { get; set; }
    // Coordonnées en pixels de l'image de la dernière page rendue (300 DPI).
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Dimensions de l'image rendue (superposition frontend en %).</summary>
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    /// <summary>Score composite 0..1.</summary>
    public double Confidence { get; set; }

    public bool IsTarget { get; set; }

    /// <summary>Sélection manuelle de l'utilisateur via le bouton « Valider » (un seul tampon par document).</summary>
    public bool IsSelected { get; set; }
    /// <summary>Horodatage de la sélection manuelle, si applicable.</summary>
    public DateTimeOffset? SelectionDate { get; set; }

    /// <summary>Détail JSON du calcul du score (audit/calibrage).</summary>
    public string? ScoringDetails { get; set; }

    public List<ExtractedDate> ExtractedDates { get; set; } = new();
}
