using System.Globalization;
using System.Text;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Normalisation FR (sans accents) + scores des expressions confirmées du tampon cible.
/// La logique française (score de la mention « Copie Certifiée conforme à l'originale »)
/// vit ici ; l'arabe est délégué à IArabicTextNormalizationService.
/// </summary>
public sealed class TextNormalizationService : ITextNormalizationService
{
    /// <summary>Mention française confirmée portée par le tampon cible (08/12/2026).</summary>
    public const string CertifiedCopyPhrase = "Copie Certifiée conforme à l'originale";

    private readonly IArabicTextNormalizationService _arabic;
    public TextNormalizationService(IArabicTextNormalizationService arabic) => _arabic = arabic;

    public string NormalizeFrench(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var decomposed = text.Normalize(NormalizationForm.FormD).ToLowerInvariant();
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public string NormalizeArabicStrict(string? text) => _arabic.NormalizeStrict(text);
    public string NormalizeArabicSoft(string? text) => _arabic.NormalizeSoft(text);
    public double ArabicTargetScore(string? text) => _arabic.BestMatchScore(text);

    /// <summary>
    /// Score (0..1) de présence de la mention confirmée dans un texte OCR :
    /// normalisation sans accents/casse/ponctuation, puis meilleure fenêtre de tokens
    /// consécutifs (similarité caractère moyenne), avec repli sur la proportion de
    /// tokens cibles retrouvés. 1.0 = phrase exacte normalisée.
    /// </summary>
    public double FrenchCertifiedCopyScore(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var targetTokens = TokenizeFrench(CertifiedCopyPhrase);
        var tokens = TokenizeFrench(text);
        if (tokens.Length == 0 || targetTokens.Length == 0) return 0;

        var flat = string.Join(" ", tokens);
        var targetFlat = string.Join(" ", targetTokens);
        if (flat.Contains(targetFlat)) return 1.0;

        var bestWindow = 0.0;
        for (var size = Math.Max(1, targetTokens.Length - 1); size <= targetTokens.Length + 1; size++)
        {
            if (tokens.Length < size) continue;
            for (var i = 0; i + size <= tokens.Length; i++)
            {
                var matched = Math.Min(size, targetTokens.Length);
                var sum = 0.0;
                for (var j = 0; j < matched; j++)
                    sum += CharSimilarity(tokens[i + j], targetTokens[j]);
                bestWindow = Math.Max(bestWindow, sum / targetTokens.Length);
            }
        }

        var found = targetTokens.Count(tt => tokens.Any(t => CharSimilarity(t, tt) >= 0.80));
        var containment = (double)found / targetTokens.Length * 0.9;
        return Math.Clamp(Math.Max(bestWindow, containment), 0, 1);
    }

    private string[] TokenizeFrench(string text)
        => NormalizeFrench(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static double CharSimilarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return 1.0 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }
}
