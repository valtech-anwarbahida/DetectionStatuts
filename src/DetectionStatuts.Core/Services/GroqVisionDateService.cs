using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Vérification Vision via Groq (API compatible OpenAI, endpoint chat/completions).
/// La clé vient de la variable d'environnement GROQ_API_KEY (alias API_GROQ) —
/// jamais d'appsettings.json ni du frontend. Le modèle ne fournit qu'un AVIS : la date n'est acceptée par
/// l'appelant que si elle est calendairement valide (revalidée par FrenchDateParser).
/// </summary>
public sealed class GroqVisionDateService : IVisionDateVerificationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly VisionOptions _options;
    private readonly IFrenchDateParser _parser;
    private readonly ILogger<GroqVisionDateService> _logger;
    private readonly string _apiKey;

    public GroqVisionDateService(
        HttpClient http,
        IOptions<VisionOptions> options,
        IFrenchDateParser parser,
        ILogger<GroqVisionDateService> logger)
    {
        _http = http;
        _options = options.Value;
        _parser = parser;
        _logger = logger;
        // La clé est lue dans l'environnement (jamais dans appsettings.json) :
        // GROQ_API_KEY, ou API_GROQ en alias. VisionOptions.ApiKey reste un point
        // d'injection pour les tests.
        var envKey = Environment.GetEnvironmentVariable("GROQ_API_KEY")
                     ?? Environment.GetEnvironmentVariable("API_GROQ");
        _apiKey = !string.IsNullOrWhiteSpace(envKey) ? envKey : _options.ApiKey;
        if (_http.BaseAddress is null && Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var baseUri))
            _http.BaseAddress = baseUri;
        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));
        if (_http.Timeout == Timeout.InfiniteTimeSpan || _http.Timeout > timeout) _http.Timeout = timeout;
    }

    public bool IsConfigured => _options.Enabled && !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<VisionDateResult?> VerifyStampDateAsync(
        byte[] stampCropPng, string? ocrHint, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || stampCropPng is null || stampCropPng.Length == 0) return null;
        if (stampCropPng.Length > _options.MaxImageBytes)
        {
            _logger.LogWarning(
                "Vérification Vision ignorée : image de {Size} octets (limite {Max}).",
                stampCropPng.Length, _options.MaxImageBytes);
            return null;
        }

        var payload = new
        {
            model = _options.Model,
            temperature = 0,
            max_tokens = 300,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = "Tu es un expert en tampons administratifs marocains. Tu réponds uniquement en JSON.",
                },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = BuildPrompt(ocrHint) },
                        new
                        {
                            type = "image_url",
                            image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(stampCropPng) },
                        },
                    },
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Vision Groq : HTTP {Status} ({Reason}).", (int)response.StatusCode, response.ReasonPhrase);
                return null;
            }
            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!json.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) return null;
            var content = choices[0].TryGetProperty("message", out var message)
                          && message.TryGetProperty("content", out var text)
                ? text.GetString()
                : null;
            return ParseModelContent(content);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Vision Groq : délai dépassé ({Timeout} s).", _options.TimeoutSeconds);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vision Groq : appel échoué (ignoré).");
            return null;
        }
    }

    private static string BuildPrompt(string? ocrHint)
    {
        var hint = string.IsNullOrWhiteSpace(ocrHint)
            ? string.Empty
            : $"\nIndice OCR (peut être partiel et faux) : « {ocrHint} ». Ne le complète pas si l'image ne le montre pas.";
        return
            "Analyse l'image d'un tampon administratif marocain. Le tampon de la commune contient généralement " +
            "« مقاطعة » ou la mention « Copie Certifiée conforme à l'originale ».\n" +
            "1) Dis si le tampon de la commune est visible.\n" +
            "2) Lis UNIQUEMENT la date qui appartient à ce tampon (souvent rouge, inclinée, superposée au texte circulaire). " +
            "Ignore les dates des autres tampons.\n" +
            "3) N'invente JAMAIS un caractère manquant : si le jour, le mois ou l'année n'est pas lisible, dateDetected=false et normalizedDate=null.\n" +
            "Réponds STRICTEMENT en JSON avec ce schéma :\n" +
            "{\"communeStampDetected\": true|false, \"dateDetected\": true|false, " +
            "\"dateText\": \"texte lu ou null\", \"normalizedDate\": \"dd/MM/yyyy ou null\", " +
            "\"confidence\": 0.0-1.0, \"evidence\": \"courte justification visuelle\"}" + hint;
    }

    /// <summary>Parse la réponse JSON du modèle ; rejette toute date non calendaire.</summary>
    private VisionDateResult? ParseModelContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var cleaned = content.Trim();
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = cleaned.IndexOf('\n');
            if (firstNewline >= 0) cleaned = cleaned[(firstNewline + 1)..];
            var lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) cleaned = cleaned[..lastFence];
            cleaned = cleaned.Trim();
        }

        try
        {
            using var doc = JsonDocument.Parse(cleaned);
            var root = doc.RootElement;
            var commune = GetBool(root, "communeStampDetected");
            var detected = GetBool(root, "dateDetected");
            var dateText = GetString(root, "dateText");
            var normalized = GetString(root, "normalizedDate");
            var confidence = GetDouble(root, "confidence");
            var evidence = GetString(root, "evidence");

            DateOnly? validated = null;
            if (!string.IsNullOrWhiteSpace(normalized)
                && _parser.TryParse(normalized, out var parsed) && parsed is not null)
                validated = parsed.Date;

            if (detected && validated is null)
            {
                _logger.LogInformation(
                    "Vision Groq : date annoncée mais invalide/illisible (« {Text} » / « {Normalized} ») — rejetée.",
                    dateText, normalized);
                return new VisionDateResult
                {
                    CommuneStampDetected = commune, DateDetected = false,
                    DateText = dateText, NormalizedDate = null,
                    Confidence = 0, Evidence = evidence,
                };
            }

            return new VisionDateResult
            {
                CommuneStampDetected = commune,
                DateDetected = detected && validated is not null,
                DateText = dateText,
                NormalizedDate = validated?.ToString("yyyy-MM-dd"),
                Confidence = Math.Clamp(confidence, 0, 1),
                Evidence = evidence,
            };
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Vision Groq : réponse JSON illisible.");
            return null;
        }
    }

    private static bool GetBool(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double GetDouble(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
