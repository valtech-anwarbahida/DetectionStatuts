using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>
/// Règle métier fondamentale : seule la DERNIÈRE page doit être rendue/analysée.
/// Le faux IPdfProcessingService enregistre l'index réellement demandé.
/// </summary>
public sealed class LastPageProcessingServiceTests
{
    private sealed class FakePdfService(int pageCount) : IPdfProcessingService
    {
        public int RequestedIndex { get; private set; } = -1;
        public int PageCountCalls { get; private set; }
        public int GetPageCount(byte[] pdfBytes) { PageCountCalls++; return pageCount; }
        public RenderedPage RenderPageToPng(byte[] pdfBytes, int pageIndexZeroBased, int dpi)
        {
            RequestedIndex = pageIndexZeroBased;
            return new RenderedPage { PngBytes = new byte[] { 1, 2, 3 }, Width = 100, Height = 140 };
        }
    }

    private static LastPageProcessingService Create(FakePdfService fake)
        => new(fake, Options.Create(new PdfOptions { Dpi = 300 }), NullLogger<LastPageProcessingService>.Instance);

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(3, 3, 2)]
    [InlineData(15, 15, 14)]
    public async Task Process_RendersOnlyLastPage(int totalPages, int expectedPageNumber, int expectedIndex)
    {
        var fake = new FakePdfService(totalPages);
        var result = await Create(fake).ProcessAsync(new byte[] { 1 });

        Assert.Equal(totalPages, result.TotalPages);
        Assert.Equal(expectedPageNumber, result.PageNumber);
        Assert.Equal(expectedIndex, fake.RequestedIndex);
    }
}
