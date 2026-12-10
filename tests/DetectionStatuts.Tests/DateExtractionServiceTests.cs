using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services;
using Xunit;

namespace DetectionStatuts.Tests;

public sealed class DateExtractionServiceTests
{
    private readonly DateExtractionService _sut = new(new ArabicTextNormalizationService(), new TextNormalizationService(new ArabicTextNormalizationService()));

    [Theory]
    [InlineData("28/10/2024", "2024-10-28")]
    [InlineData("28-10-2024", "2024-10-28")]
    [InlineData("28.10.2024", "2024-10-28")]
    [InlineData("2024/10/28", "2024-10-28")]
    [InlineData("Fait à Rabat, le 14 Juin 2023", "2023-06-14")]
    [InlineData("28 Octo 2024", "2024-10-28")]          // forme observée dans l'échantillon
    [InlineData("28 octobre 2024", "2024-10-28")]
    [InlineData("٢٨/١٠/٢٠٢٤", "2024-10-28")]            // chiffres arabes orientaux
    [InlineData("28 أكتوبر 2024", "2024-10-28")]          // mois en arabe
    public void Extract_ValidFormats(string text, string expected)
    {
        var result = _sut.Extract(text);
        Assert.True(result.Found, text);
        Assert.Equal(expected, result.NormalizedDate);
    }

    [Theory]
    [InlineData("31/02/2024")]   // date calendaire impossible
    [InlineData("99/99/2024")]
    [InlineData("aucune date dans ce texte")]
    [InlineData("")]
    public void Extract_InvalidOrAbsent_ReturnsNotFound(string text)
    {
        var result = _sut.Extract(text);
        Assert.False(result.Found);
        Assert.Null(result.NormalizedDate); // jamais de date inventée
    }

    [Fact]
    public void SelectDefaultIndex_PicksHighestDateConfidence()
    {
        var results = new[]
        {
            new DateExtractionResult { Found = true, Date = new DateOnly(2024, 1, 1), NormalizedDate = "2024-01-01", RawText = "a", Confidence = 0.55 },
            new DateExtractionResult { Found = true, Date = new DateOnly(2024, 2, 2), NormalizedDate = "2024-02-02", RawText = "b", Confidence = 0.91 },
            new DateExtractionResult { Found = false, RawText = "c", Confidence = 0.0 },
        };
        Assert.Equal(1, _sut.SelectDefaultIndex(results));
    }

    [Fact]
    public void SelectDefaultIndex_Tie_PicksFirstAndEmptyIsMinusOne()
    {
        var tied = new[]
        {
            new DateExtractionResult { Found = true, RawText = "a", Confidence = 0.8 },
            new DateExtractionResult { Found = true, RawText = "b", Confidence = 0.8 },
        };
        Assert.Equal(0, _sut.SelectDefaultIndex(tied));
        Assert.Equal(-1, _sut.SelectDefaultIndex(Array.Empty<DateExtractionResult>()));
    }

    [Fact]
    public void ExtractFromTexts_NoDate_ReturnsBestSingleTextOnly()
    {
        var results = new List<OcrResult>
        {
            new() { Text = "texte brouillon faible", MeanConfidence = 0.2, Language = "ara" },
            new() { Text = "meilleur texte OCR unique", MeanConfidence = 0.9, Language = "ara+fra" },
            new() { Text = "autre variante", MeanConfidence = 0.5, Language = "fra" },
        };
        var result = _sut.ExtractFromTexts(results);
        Assert.False(result.Found);
        Assert.Equal("meilleur texte OCR unique", result.RawText.Trim());

        // Le signal (mention confirmée) prime sur la confiance moyenne d'un fragment vide.
        var signalBest = _sut.ExtractFromTexts(new List<OcrResult>
        {
            new() { Text = "fragment court", MeanConfidence = 0.95, Language = "fra" },
            new() { Text = "Copie Certifiée conforme à l'originale", MeanConfidence = 0.4, Language = "fra" },
        });
        Assert.False(signalBest.Found);
        Assert.Equal("Copie Certifiée conforme à l'originale", signalBest.RawText.Trim());
    }

    [Fact]
    public void ExtractFromTexts_VotesBetweenVariants()
    {
        var results = new List<OcrResult>
        {
            new() { Text = "Copie certifiée le 28 Octo 2024", MeanConfidence = 0.9, Language = "ara+fra" },
            new() { Text = "28/10/2024", MeanConfidence = 0.8, Language = "ara+fra" },
            new() { Text = "texte illisible", MeanConfidence = 0.3, Language = "ara" },
        };
        var result = _sut.ExtractFromTexts(results);
        Assert.True(result.Found);
        Assert.Equal("2024-10-28", result.NormalizedDate);
        Assert.True(result.Confidence > 0.65, $"confiance={result.Confidence}");
    }
}
