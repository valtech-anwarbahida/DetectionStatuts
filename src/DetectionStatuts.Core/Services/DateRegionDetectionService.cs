using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Zones dates probables dans un résultat OCR : token date numérique complet,
/// ou cluster même-ligne [jour] mois année autour d'un mot-année (19xx/20xx)
/// avec mois reconnu par IFrenchDateParser. Boîtes élargies, bornées à l'image.
/// </summary>
public sealed class DateRegionDetectionService : IDateRegionDetectionService
{
    private readonly IFrenchDateParser _parser;
    public DateRegionDetectionService(IFrenchDateParser parser) => _parser = parser;

    public IReadOnlyList<ImageRect> FindDateRegions(OcrResult ocr, int imageWidth, int imageHeight)
    {
        var words = ocr.Words.Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
        if (words.Count == 0 || imageWidth <= 0 || imageHeight <= 0) return Array.Empty<ImageRect>();
        var rects = new List<ImageRect>();

        foreach (var word in words)
        {
            // Token date numérique complet (ex. 28/10/2024 lu en un mot).
            if (_parser.TryParse(word.Text, out _) && word.Text.Any(char.IsDigit))
                rects.Add(Expand(word, imageWidth, imageHeight, marginFactor: 1.2));
        }

        foreach (var yearWord in words.Where(IsYearWord))
        {
            var sameLine = words.Where(w =>
                Math.Abs(CenterY(w) - CenterY(yearWord)) <= Math.Max(w.Height, yearWord.Height) * 0.75).ToList();
            var cluster = new List<OcrWord> { yearWord };
            // Mois : mot de la même ligne accepté comme mois FR, le plus proche de l'année.
            var monthWord = sameLine
                .Where(w => !ReferenceEquals(w, yearWord) && _parser.IsMonthToken(w.Text, out _, out _))
                .OrderBy(w => Math.Abs(w.X - yearWord.X))
                .FirstOrDefault();
            if (monthWord is not null) cluster.Add(monthWord);
            // Jour : mot numérique 1-31 de la même ligne, avant le mois (ou avant l'année).
            var anchorX = monthWord?.X ?? yearWord.X;
            var dayWord = sameLine
                .Where(w => !cluster.Contains(w) && IsDayWord(w.Text))
                .Where(w => w.X + w.Width <= anchorX + w.Height)
                .OrderByDescending(w => w.X)
                .FirstOrDefault();
            if (dayWord is not null) cluster.Add(dayWord);
            if (monthWord is null && dayWord is null) continue; // année seule : zone trop incertaine

            var union = Union(cluster);
            rects.Add(Expand(union, imageWidth, imageHeight, marginFactor: 1.0));
        }

        var deduped = new List<ImageRect>();
        foreach (var rect in rects.OrderBy(r => r.Y).ThenBy(r => r.X))
        {
            if (deduped.Any(k => ImageProcessingService.IoU(k, rect) > 0.5)) continue;
            deduped.Add(rect);
        }
        return deduped;
    }

    private static double CenterY(OcrWord w) => w.Y + w.Height / 2.0;

    private static bool IsYearWord(OcrWord word)
    {
        var digits = DigitsOnly(word.Text);
        return digits.Length == 4 && int.TryParse(digits, out var year) && year is >= 1900 and <= 2100;
    }

    private static bool IsDayWord(string text)
    {
        var digits = DigitsOnly(text);
        return digits.Length is >= 1 and <= 2 && int.TryParse(digits, out var day) && day is >= 1 and <= 31;
    }

    /// <summary>Normalise les confusions OCR dans les tokens numériques : O/o->0, l/I/|->1, séparateurs retirés.</summary>
    private static string DigitsOnly(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in text.Trim())
        {
            if (char.IsDigit(ch)) sb.Append(ch);
            else if (ch is 'O' or 'o') sb.Append('0');
            else if (ch is 'l' or 'I' or '|') sb.Append('1');
            else if (ch is '/' or '-' or '.') continue;
            else return string.Empty;
        }
        return sb.ToString();
    }

    private static OcrWord Union(List<OcrWord> words)
    {
        var x0 = words.Min(w => w.X);
        var y0 = words.Min(w => w.Y);
        var x1 = words.Max(w => w.X + w.Width);
        var y1 = words.Max(w => w.Y + w.Height);
        return new OcrWord
        {
            Text = string.Join(" ", words.Select(w => w.Text)),
            Confidence = words.Average(w => w.Confidence),
            X = x0, Y = y0, Width = x1 - x0, Height = y1 - y0,
        };
    }

    private static ImageRect Expand(OcrWord word, int imageWidth, int imageHeight, double marginFactor)
    {
        var mx = (int)(word.Height * marginFactor);
        var my = (int)(word.Height * marginFactor * 0.75);
        var x0 = Math.Clamp(word.X - mx, 0, imageWidth - 1);
        var y0 = Math.Clamp(word.Y - my, 0, imageHeight - 1);
        var x1 = Math.Clamp(word.X + word.Width + mx, x0 + 1, imageWidth);
        var y1 = Math.Clamp(word.Y + word.Height + my, y0 + 1, imageHeight);
        return new ImageRect(x0, y0, x1 - x0, y1 - y0);
    }
}
