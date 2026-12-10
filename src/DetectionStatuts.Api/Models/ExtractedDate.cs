using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace DetectionStatuts.Api.Models;

/// <summary>Entité EF — date extraite dans la zone du tampon cible. Null tant qu'aucune date fiable.</summary>
public sealed class ExtractedDate
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;

    public int StampId { get; set; }
    public DetectedStamp Stamp { get; set; } = null!;

    [Column("ExtractedDate")]
    public DateOnly? ExtractedDateValue { get; set; }

    public double Confidence { get; set; }
    public bool IsValidated { get; set; }
    /// <summary>Date sélectionnée par défaut (confiance d'extraction la plus élevée parmi les tampons cibles).</summary>
    public bool IsSelected { get; set; }
    /// <summary>Angle de rotation appliqué pour la lecture gagnante (degrés OpenCV), si reconnaissance spécialisée.</summary>
    public double? RotationAngle { get; set; }
    /// <summary>Configuration OCR gagnante (langue/PSM/variante), pour audit.</summary>
    [MaxLength(80)]
    public string? OcrConfig { get; set; }
    // Zone de date dans l'image tournée utilisée pour la lecture (crop redressé).
    public int? RegionX { get; set; }
    public int? RegionY { get; set; }
    public int? RegionWidth { get; set; }
    public int? RegionHeight { get; set; }
    public DateTimeOffset? ValidationDate { get; set; }

    /// <summary>
    /// Statut de l'extraction de date : DateDetected (date lue par OCR) ou
    /// ManualVerificationRequired (aucune date fiable, saisie manuelle requise).
    /// </summary>
    [MaxLength(40)]
    public string ExtractionStatus { get; set; } = ExtractionStatuses.ManualVerificationRequired;

    /// <summary>Confirmation explicite de la date par l'utilisateur (action distincte de la sélection du tampon).
    /// Synchronisé avec <see cref="IsValidated"/> pour compatibilité avec l'ancien endpoint de validation.</summary>
    public bool IsConfirmed { get; set; }
    /// <summary>Horodatage de la confirmation de la date, si applicable.</summary>
    public DateTimeOffset? ConfirmationDate { get; set; }

    /// <summary>
    /// Date partielle « yyyy-MM » (mois + année lus par OCR, jour illisible).
    /// Ne complète jamais <see cref="ExtractedDateValue"/> : aide à la saisie manuelle du jour.
    /// </summary>
    [MaxLength(7)]
    public string? PartialDate { get; set; }
}

public static class ExtractionStatuses
{
    public const string DateDetected = "DateDetected";
    public const string ManualVerificationRequired = "ManualVerificationRequired";
}
