using DetectionStatuts.Api.Models;

namespace DetectionStatuts.Api.DTOs;

/// <summary>Formulaire d'upload multipart.</summary>
public sealed class DocumentUploadDto
{
    public IFormFile? File { get; set; }
}

public sealed class StampDetectionDto
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int PageNumber { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public double Confidence { get; set; }
    public bool IsTarget { get; set; }
    /// <summary>Tampon sélectionné manuellement par l'utilisateur (« Valider »), si applicable.</summary>
    public bool IsSelected { get; set; }
    public DateTimeOffset? SelectionDate { get; set; }

    public static StampDetectionDto FromEntity(DetectedStamp s) => new()
    {
        Id = s.Id, DocumentId = s.DocumentId, PageNumber = s.PageNumber,
        X = s.X, Y = s.Y, Width = s.Width, Height = s.Height,
        ImageWidth = s.ImageWidth, ImageHeight = s.ImageHeight,
        Confidence = s.Confidence, IsTarget = s.IsTarget,
        IsSelected = s.IsSelected, SelectionDate = s.SelectionDate,
    };
}

public sealed class DateExtractionDto
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int StampId { get; set; }
    /// <summary>Date normalisée yyyy-MM-dd, null si revue manuelle sans date fiable.</summary>
    public DateOnly? ExtractedDate { get; set; }
    public double Confidence { get; set; }
    public bool IsValidated { get; set; }
    /// <summary>Sélectionnée par défaut (confiance d'extraction la plus élevée).</summary>
    public bool IsSelected { get; set; }
    /// <summary>Rotation appliquée pour la lecture gagnante (degrés), si reconnaissance spécialisée.</summary>
    public double? RotationAngle { get; set; }
    public string? OcrConfig { get; set; }
    public int? RegionX { get; set; }
    public int? RegionY { get; set; }
    public int? RegionWidth { get; set; }
    public int? RegionHeight { get; set; }
    public DateTimeOffset? ValidationDate { get; set; }
    /// <summary>DateDetected | ManualVerificationRequired.</summary>
    public string ExtractionStatus { get; set; } = string.Empty;
    /// <summary>Date confirmée explicitement par l'utilisateur.</summary>
    public bool IsConfirmed { get; set; }
    public DateTimeOffset? ConfirmationDate { get; set; }
    /// <summary>Date partielle « yyyy-MM » (mois+année OCR, jour illisible), si applicable.</summary>
    public string? PartialDate { get; set; }

    public static DateExtractionDto FromEntity(ExtractedDate r) => new()
    {
        Id = r.Id, DocumentId = r.DocumentId, StampId = r.StampId,
        ExtractedDate = r.ExtractedDateValue,
        Confidence = r.Confidence, IsValidated = r.IsValidated, IsSelected = r.IsSelected,
        RotationAngle = r.RotationAngle, OcrConfig = r.OcrConfig,
        RegionX = r.RegionX, RegionY = r.RegionY, RegionWidth = r.RegionWidth, RegionHeight = r.RegionHeight,
        ValidationDate = r.ValidationDate,
        ExtractionStatus = r.ExtractionStatus, IsConfirmed = r.IsConfirmed, ConfirmationDate = r.ConfirmationDate,
        PartialDate = r.PartialDate,
    };
}

/// <summary>Résultat documentaire exposé au client (aucun chemin physique).</summary>
public sealed class DocumentResultDto
{
    public int Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public int TotalPages { get; set; }
    public int AnalyzedPageNumber { get; set; }
    public DateTimeOffset UploadDate { get; set; }
    public string Status { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<StampDetectionDto> Stamps { get; set; } = new();
    public List<DateExtractionDto> Dates { get; set; } = new();

    public static DocumentResultDto FromEntity(Document d, bool includeResults = true) => new()
    {
        Id = d.Id, FileName = d.FileName, TotalPages = d.TotalPages,
        AnalyzedPageNumber = d.AnalyzedPageNumber, UploadDate = d.UploadDate,
        Status = d.Status, FileSizeBytes = d.FileSizeBytes, ErrorMessage = d.ErrorMessage,
        StartedAt = d.StartedAt, CompletedAt = d.CompletedAt,
        Stamps = includeResults ? d.DetectedStamps.OrderByDescending(s => s.Confidence).Select(StampDetectionDto.FromEntity).ToList() : new(),
        Dates = includeResults ? d.ExtractedDates.Select(DateExtractionDto.FromEntity).ToList() : new(),
    };
}

public sealed class ValidateResultDto
{
    public bool IsValidated { get; set; }
    /// <summary>Date corrigée manuellement (yyyy-MM-dd), optionnelle.</summary>
    public DateOnly? CorrectedDate { get; set; }
}

/// <summary>
/// Réponse de POST /api/documents/{id}/stamps/{stampId}/validate :
/// sélection manuelle du tampon + extraction OCR de SA date uniquement.
/// Aucune date n'est jamais inventée : si l'OCR échoue, DateDetected=false et
/// ExtractedDate/FormattedDate sont null (saisie manuelle côté client).
/// </summary>
public sealed class StampValidationResultDto
{
    public bool Success { get; set; } = true;
    public int SelectedStampId { get; set; }
    /// <summary>Libellé « Candidate N » (N = rang du tampon par confiance décroissante, comme affiché).</summary>
    public string Candidate { get; set; } = string.Empty;
    public int Rank { get; set; }
    /// <summary>Confiance du tampon candidat (0..1), telle que détectée — jamais modifiée.</summary>
    public double Confidence { get; set; }
    public bool DateDetected { get; set; }
    /// <summary>Enregistrement ExtractedDates créé/mis à jour (confirmation de date via PUT /api/results/{dateId}/validate).</summary>
    public int DateId { get; set; }
    /// <summary>Date normalisée yyyy-MM-dd, null si non détectée.</summary>
    public DateOnly? ExtractedDate { get; set; }
    /// <summary>Date au format dd/MM/yyyy pour l'affichage, null si non détectée.</summary>
    public string? FormattedDate { get; set; }
    /// <summary>Confiance OCR de la date (0..1) ; 0 si non détectée.</summary>
    public double OcrConfidence { get; set; }
    /// <summary>DateDetected | ManualVerificationRequired.</summary>
    public string Status { get; set; } = string.Empty;
    /// <summary>Image de la zone de date redressée disponible (GET .../dates/{DateId}/crop).</summary>
    public bool HasDateCrop { get; set; }
    public bool IsConfirmed { get; set; }
    public DateTimeOffset? ConfirmationDate { get; set; }
    /// <summary>Date partielle « yyyy-MM » si le jour est illisible mais mois+année lus ; sinon null.</summary>
    public string? PartialDate { get; set; }
    public int? PartialMonth { get; set; }
    public int? PartialYear { get; set; }
    /// <summary>Libellé français du partiel, ex. « Octobre 2024 » ; null si aucun partiel.</summary>
    public string? PartialFormatted { get; set; }
    /// <summary>
    /// Origine lisible de la date : variante OCR du tampon (ex. « fra PSM11 gris »), mention
    /// « Fait à … le … (date du document) » ou « date unique de la page ». Null si aucune date.
    /// </summary>
    public string? DateSource { get; set; }
    /// <summary>
    /// Vrai pour un simple aperçu en lecture seule (? Afficher la date ?) : rien n'a ?t?
    /// enregistr?, ni sélection de tampon ni date ; l'interface ne propose pas de confirmation.
    /// </summary>
    public bool IsPreview { get; set; }
}
