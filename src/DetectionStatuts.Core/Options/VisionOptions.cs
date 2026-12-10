namespace DetectionStatuts.Core.Options;

/// <summary>
/// Vérification Vision (Groq, API compatible OpenAI) en complément de l'OCR.
/// La clé n'est JAMAIS dans le code source : variable d'environnement GROQ_API_KEY
/// ou configuration locale (user secrets / appsettings.Development.json).
/// </summary>
public sealed class VisionOptions
{
    public const string SectionName = "Vision";

    /// <summary>Activation de la vérification (la clé reste indispensable).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Clé API Groq. Vide en configuration : la clé est lue dans la variable
    /// d'environnement GROQ_API_KEY (alias API_GROQ). Propriété conservée pour les tests.
    /// Jamais exposée au frontend.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Modèle Vision demandé.</summary>
    public string Model { get; set; } = "qwen/qwen3.8-27b";

    /// <summary>Base de l'API compatible OpenAI.</summary>
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";

    /// <summary>Délai maximal d'un appel Vision (secondes).</summary>
    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>Taille maximale de l'image envoyée (octets) : au-delà, appel ignoré.</summary>
    public int MaxImageBytes { get; set; } = 4_000_000;
}
