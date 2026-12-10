using DetectionStatuts.Core.Services;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>Mention française confirmée du tampon cible :
/// « Copie Certifiée conforme à l'originale » (confirmée le 08/12/2026).</summary>
public sealed class StampDetectionServiceTests
{
    [Theory]
    [InlineData("Copie Certifiée conforme à l'originale", 1.0)]
    [InlineData("copie certifiee conforme a l originale", 1.0)] // sans accents / minuscules
    [InlineData("... Copie Certifiée conforme à l'originale ... rendue à l'intéressé", 1.0)]
    [InlineData("COPIE CERTIFIEE CONFORME A L ORIGINALE", 1.0)]
    public void FrenchCertifiedCopyScore_ExactPhraseNormalized_IsOne(string text, double expected)
    {
        Assert.Equal(expected, StampDetectionService.FrenchCertifiedCopyScore(text), precision: 10);
    }

    [Fact]
    public void FrenchCertifiedCopyScore_OcrNoise_StillHigh()
    {
        // fautes OCR légères : cédille manquante, lettre confondue
        var score = StampDetectionService.FrenchCertifiedCopyScore("Copie Certifiee conforme a l'originaie");
        Assert.True(score >= 0.85, $"score={score}");
    }

    [Fact]
    public void FrenchCertifiedCopyScore_PartialPhrase_IsBelowTargetThreshold()
    {
        var score = StampDetectionService.FrenchCertifiedCopyScore("copie conforme au dossier");
        Assert.True(score < 0.85, $"score={score}");
    }

    [Fact]
    public void FrenchCertifiedCopyScore_UnrelatedText_IsLow()
    {
        Assert.True(StampDetectionService.FrenchCertifiedCopyScore("M. El Mehdi BAHRAOUI Administrateur") < 0.5);
        Assert.Equal(0, StampDetectionService.FrenchCertifiedCopyScore(""));
        Assert.Equal(0, StampDetectionService.FrenchCertifiedCopyScore(null));
    }
}
