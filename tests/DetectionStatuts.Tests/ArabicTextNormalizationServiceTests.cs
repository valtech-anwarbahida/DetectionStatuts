using DetectionStatuts.Core.Services;
using Xunit;

namespace DetectionStatuts.Tests;

public sealed class ArabicTextNormalizationServiceTests
{
    private readonly ArabicTextNormalizationService _sut = new();

    [Fact]
    public void NormalizeStrict_RemovesDiacriticsAndTatweel()
    {
        // مَقَاطَعَة avec fatha + tatweel insérée
        var input = "مَقَاطَعَـة";
        Assert.Equal("مقاطعة", _sut.NormalizeStrict(input));
    }

    [Fact]
    public void NormalizeStrict_UnifiesAlefForms()
    {
        Assert.Equal("اسلام", _sut.NormalizeStrict("إسلام"));
        Assert.Equal("ام", _sut.NormalizeStrict("آم"));
    }

    [Fact]
    public void NormalizeSoft_MapsTaMarbutaToHa()
    {
        Assert.Equal("مقاطعه", _sut.NormalizeSoft("مقاطعة"));
    }

    [Fact]
    public void BestMatchScore_ExactWord_IsOne()
    {
        Assert.Equal(1.0, _sut.BestMatchScore("مقاطعة"), precision: 10);
    }

    [Fact]
    public void BestMatchScore_SoftVariant_IsOne()
    {
        // Confusion OCR très fréquente ة/ه : couverte par la normalisation souple.
        Assert.Equal(1.0, _sut.BestMatchScore("مقاطعه"), precision: 10);
    }

    [Fact]
    public void BestMatchScore_EmbeddedInSentence_FindsTarget()
    {
        var score = _sut.BestMatchScore("ختم مقاطعة السويسي عمالة الرباط");
        Assert.True(score >= ArabicTextNormalizationService.StrongThreshold, $"score={score}");
    }

    [Fact]
    public void BestMatchScore_UnrelatedText_BelowThreshold()
    {
        Assert.True(_sut.BestMatchScore("bon pour acceptation du mandat") < 0.72);
        Assert.False(_sut.ContainsTarget("administrateur directeur general"));
    }
}
