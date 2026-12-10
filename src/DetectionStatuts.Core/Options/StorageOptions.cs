namespace DetectionStatuts.Core.Options;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";
    /// <summary>Racine de stockage des fichiers (relatif au dossier de l'application si relatif).
    /// Les chemins physiques ne sont jamais exposés dans les DTO.</summary>
    public string RootPath { get; set; } = "Storage";
    public long MaxFileSizeMb { get; set; } = 20;
}
