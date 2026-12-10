using System.ComponentModel.DataAnnotations;

namespace DetectionStatuts.Api.Models;

/// <summary>Entité EF — métadonnées d'un PDF importé (le fichier vit sur le disque, jamais exposé par chemin).</summary>
public sealed class Document
{
    public int Id { get; set; }

    [MaxLength(260)]
    public required string FileName { get; set; }

    /// <summary>Chemin RELATIF interne (Storage). Ne jamais sérialiser vers le client.</summary>
    [MaxLength(500)]
    public required string FilePath { get; set; }

    public int TotalPages { get; set; }

    /// <summary>Toujours égal à TotalPages : seule la dernière page est analysée.</summary>
    public int AnalyzedPageNumber { get; set; }

    public DateTimeOffset UploadDate { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Uploaded | Processing | Completed | NoStampFound | ManualReviewRequired | Failed</summary>
    [MaxLength(40)]
    public required string Status { get; set; }

    public long FileSizeBytes { get; set; }

    [MaxLength(2000)]
    public string? ErrorMessage { get; set; }

    public List<DetectedStamp> DetectedStamps { get; set; } = new();
    public List<ExtractedDate> ExtractedDates { get; set; } = new();
}

public static class DocumentStatus
{
    public const string Uploaded = "Uploaded";
    public const string Processing = "Processing";
    public const string Completed = "Completed";
    public const string NoStampFound = "NoStampFound";
    public const string ManualReviewRequired = "ManualReviewRequired";
    public const string Failed = "Failed";
}
