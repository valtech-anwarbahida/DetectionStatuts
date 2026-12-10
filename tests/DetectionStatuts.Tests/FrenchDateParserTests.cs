using DetectionStatuts.Core.Services;
using Xunit;

namespace DetectionStatuts.Tests;

public sealed class FrenchDateParserTests
{
    private readonly FrenchDateParser _sut = new();

    [Theory]
    [InlineData("28 Janv 2024", "2024-01-28")]
    [InlineData("5 Févr 2024", "2024-02-05")]
    [InlineData("3 Mars 2024", "2024-03-03")]
    [InlineData("1 Avr 2024", "2024-04-01")]
    [InlineData("9 Mai 2024", "2024-05-09")]
    [InlineData("12 Juin 2024", "2024-06-12")]
    [InlineData("7 Juil 2024", "2024-07-07")]
    [InlineData("15 Août 2024", "2024-08-15")]
    [InlineData("20 Sept 2024", "2024-09-20")]
    [InlineData("28 Octo 2024", "2024-10-28")]   // forme de l'image de référence
    [InlineData("28 Octobre 2024", "2024-10-28")]
    [InlineData("28 Octu 2024", "2024-10-28")]   // OCR : o lu u
    [InlineData("28 Octü:2024", "2024-10-28")]   // OCR : o lu u + séparateur ':'
    [InlineData("28 Octo:2024", "2024-10-28")]
    [InlineData("4 Octobre 2024", "2024-10-04")]
    [InlineData("11 Nov 2024", "2024-11-11")]
    [InlineData("31 Déc 2024", "2024-12-31")]
    [InlineData("28/10/2024", "2024-10-28")]
    [InlineData("2024-10-28", "2024-10-28")]
    [InlineData("28.10.2024", "2024-10-28")]
    public void TryParse_ValidFrenchDates(string text, string expected)
    {
        Assert.True(_sut.TryParse(text, out var result), text);
        Assert.Equal(expected, result!.NormalizedDate);
    }

    [Theory]
    [InlineData("28 Oct0 2024")]     // 0 lu à la place de o
    [InlineData("28 0ctobre 2024")]  // 0 à la place de O initial
    [InlineData("28 0ct0bre 2024")]
    [InlineData("28 Octo 2O24")]     // année avec lettre O
    public void TryParse_OcrConfusions_Tolerated(string text)
    {
        Assert.True(_sut.TryParse(text, out var result), text);
        Assert.Equal("2024-10-28", result!.NormalizedDate);
    }

    [Theory]
    [InlineData("32 Octo 2024")]  // jour impossible
    [InlineData("28 Fooo 2024")]  // mois inconnu
    [InlineData("28 Octo 1800")]  // année hors plage
    [InlineData("aucune date ici")]
    [InlineData("")]
    public void TryParse_Invalid_ReturnsFalse(string text)
    {
        Assert.False(_sut.TryParse(text, out _));
    }

    [Fact]
    public void IsMonthToken_ExactAndFuzzy()
    {
        Assert.True(_sut.IsMonthToken("Octo", out var m, out var sim));
        Assert.Equal(10, m);
        Assert.True(sim >= 0.99);
        Assert.True(_sut.IsMonthToken("0ct0bre", out var m2, out _));
        Assert.Equal(10, m2);
        Assert.False(_sut.IsMonthToken("bonjour", out _, out _));
    }

    [Theory]
    [InlineData("Octo 2024", "2024-10")]
    [InlineData("28 Octo 2024", "2024-10")]      // mois+année présents dans une date complète
    [InlineData("32 Octo 2024", "2024-10")]       // jour impossible, mais mois+année réels
    [InlineData("Octobre 2024", "2024-10")]
    [InlineData("2024 Octo", "2024-10")]
    [InlineData("10/2024", "2024-10")]
    [InlineData("2024-10", "2024-10")]
    [InlineData("Mai 2024", "2024-05")]
    [InlineData("28 0ct0bre 2024", "2024-10")]    // confusion OCR sur le mois
    public void TryParsePartial_MonthYearPresent(string text, string expected)
    {
        Assert.True(_sut.TryParsePartial(text, out var result), text);
        Assert.Equal(expected, result!.NormalizedPartial);
    }

    [Theory]
    [InlineData("Octo 204")]       // année tronquée : le dernier chiffre ne se devine pas
    [InlineData("Octo 1800")]      // année hors plage
    [InlineData("Fooo 2024")]      // mois inconnu
    [InlineData("Bonjour 2024")]   // aucun mois
    [InlineData("2024")]           // année seule : trop faible
    [InlineData("")]
    public void TryParsePartial_Insufficient_ReturnsFalse(string text)
    {
        Assert.False(_sut.TryParsePartial(text, out _), text);
    }
}
