using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Normalisation arabe + fuzzy matching sur la cible « مقاطعة ».
/// Deux niveaux : strict (alifs/tatweel/diacritiques) puis souple (confusions OCR des tampons :
/// ة/ه, ى/ي...). Aucune égalité stricte n'est exigée : le score est le meilleur ratio
/// de Levenshtein entre la cible et chaque token (et chaque fenêtre sans espaces) du texte.
/// </summary>
public sealed partial class ArabicTextNormalizationService : IArabicTextNormalizationService
{
    public string TargetWord => "مقاطعة";
    public const double DefaultThreshold = 0.72;
    public const double StrongThreshold = 0.85;

    private static readonly Dictionary<char, char> AlefMap = new()
    {
        ['إ'] = 'ا', ['أ'] = 'ا', ['آ'] = 'ا', ['ٱ'] = 'ا',
    };

    public string NormalizeStrict(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var s = text.Normalize(NormalizationForm.FormC);
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch == '\u0640') continue;                       // tatweel
            if (ch >= '\u064B' && ch <= '\u0652') continue;     // diacritiques
            if (ch == '\u0670') continue;                       // exposant
            sb.Append(AlefMap.TryGetValue(ch, out var rep) ? rep : ch);
        }
        var cleaned = NonLetterRegex().Replace(sb.ToString(), " ");
        return SpaceRegex().Replace(cleaned, " ").Trim();
    }

    public string NormalizeSoft(string? text)
    {
        var s = NormalizeStrict(text);
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            sb.Append(ch switch
            {
                'ة' => 'ه',
                'ى' => 'ي',
                'ؤ' => 'و',
                'ئ' => 'ي',
                _ => ch,
            });
        }
        return sb.ToString();
    }

    public double BestMatchScore(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var target = NormalizeSoft(TargetWord);
        var normalized = NormalizeSoft(text);
        if (normalized.Length == 0) return 0;

        var best = 0.0;
        foreach (var token in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            best = Math.Max(best, Similarity(token, target));

        // Fenêtres sur le texte sans espaces : couvre un mot coupé en deux par l'OCR/l'encre du tampon.
        var flat = normalized.Replace(" ", "");
        for (var len = Math.Max(3, target.Length - 1); len <= target.Length + 1; len++)
        {
            if (flat.Length < len) break;
            for (var i = 0; i + len <= flat.Length; i++)
                best = Math.Max(best, Similarity(flat.Substring(i, len), target));
        }
        return best;
    }

    public bool ContainsTarget(string? text, double threshold = DefaultThreshold)
        => BestMatchScore(text) >= threshold;

    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var dist = Levenshtein(a, b);
        return 1.0 - (double)dist / Math.Max(a.Length, b.Length);
    }

    private static int Levenshtein(string a, string b)
    {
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
        return prev[b.Length];
    }

    [GeneratedRegex(@"[^\p{L}\p{Nd}\s]")]
    private static partial Regex NonLetterRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();
}
