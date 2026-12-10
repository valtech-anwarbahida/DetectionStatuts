namespace DetectionStatuts.Core.Options;

public sealed class PdfOptions
{
    public const string SectionName = "Pdf";
    /// <summary>Résolution de rendu de la dernière page (défaut 300 DPI).</summary>
    public int Dpi { get; set; } = 300;
    /// <summary>Résolution de re-rendu de la dernière page pour l'extraction de date
    /// (défaut 400 DPI : les petits caractères de date y gagnent en lisibilité OCR).</summary>
    public int DateExtractionDpi { get; set; } = 400;
}
