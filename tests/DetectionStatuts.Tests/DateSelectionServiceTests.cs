using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>
/// Sélection de la date du tampon de la commune : une date d'un autre tampon ne doit
/// JAMAIS gagner, même avec un score OCR supérieur ; en cas de doute, aucun choix.
/// </summary>
public sealed class DateSelectionServiceTests
{
    private static readonly DateOnly Oct28 = new(2024, 10, 28);
    private static readonly DateOnly Nov15 = new(2024, 11, 15);
    private static readonly DateOnly Dec02 = new(2024, 12, 2);

    private readonly DateSelectionService _sut = new(NullLogger<DateSelectionService>.Instance);

    [Fact]
    public void ThreeStamps_HigherOcrOnOtherStamps_SelectsCommuneStampDate()
    {
        // Exemple obligatoire de la mission : 99 % / 85 % / 98 %, seule la 85 % appartient
        // au tampon de la commune.
        var result = _sut.Select(new[]
        {
            Candidate(stampId: 1, commune: false, stampConf: 0.90, dateConf: 0.99, Nov15),
            Candidate(stampId: 2, commune: true, stampConf: 0.53, dateConf: 0.85, Oct28),
            Candidate(stampId: 3, commune: false, stampConf: 0.95, dateConf: 0.98, Dec02),
        });

        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal(2, result.SelectedStampId);
        Assert.False(result.IsAmbiguous);
    }

    [Fact]
    public void NoCommuneStamp_ReturnsNothing()
    {
        var result = _sut.Select(new[]
        {
            Candidate(1, commune: false, 0.9, 0.99, Nov15),
            Candidate(2, commune: false, 0.8, 0.97, Dec02),
        });

        Assert.Null(result.SelectedIndex);
        Assert.Null(result.SelectedStampId);
        Assert.Contains("commune", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CommuneStampWithoutReadableDate_ReturnsNothing()
    {
        var result = _sut.Select(new[]
        {
            Candidate(1, commune: true, 0.6, 0.0, null, hasFullDate: false),
            Candidate(2, commune: false, 0.95, 0.99, Nov15),
        });

        Assert.Null(result.SelectedIndex);
        Assert.Null(result.SelectedStampId);
    }

    [Fact]
    public void TwoCommuneStamps_CloseDifferentDates_IsAmbiguous_NoChoice()
    {
        var result = _sut.Select(new[]
        {
            Candidate(1, commune: true, 0.55, 0.80, Oct28),
            Candidate(2, commune: true, 0.54, 0.79, Nov15),
        });

        Assert.Null(result.SelectedIndex);
        Assert.True(result.IsAmbiguous);
    }

    [Fact]
    public void TwoCommuneStamps_SameDate_SelectsBest()
    {
        var result = _sut.Select(new[]
        {
            Candidate(1, commune: true, 0.55, 0.70, Oct28),
            Candidate(2, commune: true, 0.60, 0.90, Oct28),
        });

        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal(2, result.SelectedStampId);
    }

    [Fact]
    public void PageFallbackDate_LosesAgainstDateReadInStamp()
    {
        var page = Candidate(1, commune: true, 0.55, 0.84, Oct28);
        page = new StampDateCandidate
        {
            StampId = page.StampId, IsCommuneStamp = true, StampConfidence = page.StampConfidence,
            DateConfidence = page.DateConfidence, HasFullDate = true, Date = page.Date,
            FromPageFallback = true,
        };
        var inStamp = Candidate(2, commune: true, 0.50, 0.72, Nov15);

        var result = _sut.Select(new[] { page, inStamp });

        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal(2, result.SelectedStampId);
    }

    [Fact]
    public void VisionConfirmation_BreaksTie()
    {
        var notConfirmed = Candidate(1, commune: true, 0.55, 0.80, Oct28);
        var confirmed = new StampDateCandidate
        {
            StampId = 2,
            IsCommuneStamp = true,
            StampConfidence = 0.55,
            DateConfidence = 0.79,
            HasFullDate = true,
            Date = Nov15,
            VisionConfirmsStamp = true,
            VisionDateConfidence = 0.95,
        };

        var result = _sut.Select(new[] { notConfirmed, confirmed });

        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal(2, result.SelectedStampId);
    }

    [Fact]
    public void LowCompositeScore_ReturnsNothing()
    {
        var result = _sut.Select(new[]
        {
            Candidate(1, commune: true, 0.10, 0.15, Oct28),
        });

        Assert.Null(result.SelectedIndex);
    }

    private static StampDateCandidate Candidate(
        int stampId, bool commune, double stampConf, double dateConf, DateOnly? date, bool hasFullDate = true)
        => new()
        {
            StampId = stampId,
            IsCommuneStamp = commune,
            StampConfidence = stampConf,
            DateConfidence = dateConf,
            HasFullDate = hasFullDate && date is not null,
            Date = date,
        };
}
