namespace DetectionStatuts.Api.Helpers;

/// <summary>Chemins de stockage : résolution sous la racine configurée, jamais d'exposition client.</summary>
public static class StoragePathHelper
{
    public static string ResolveRoot(string configuredPath, string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath)) configuredPath = "Storage";
        var full = Path.IsPathRooted(configuredPath)
            ? Path.GetFullPath(configuredPath)
            : Path.GetFullPath(Path.Combine(contentRootPath, configuredPath));
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>Résout un chemin relatif stocké en vérifiant qu'il reste sous la racine.</summary>
    public static string ResolveUnderRoot(string rootPath, string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(rootPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(rootPath);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chemin de stockage invalide.");
        return full;
    }

    public static string ToRelative(string rootPath, string absolutePath)
        => Path.GetRelativePath(rootPath, absolutePath).Replace(Path.DirectorySeparatorChar, '/');
}
