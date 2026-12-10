using System.Net;
using System.Text;
using System.Text.Json;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DetectionStatuts.Tests;

/// <summary>
/// Vérification Vision (Groq) : parsing JSON structuré, rejet des dates invalides,
/// gestion des erreurs HTTP et absence de clé. Aucun appel réseau réel.
/// </summary>
public sealed class VisionDateServiceTests
{
    [Fact]
    public async Task ValidDate_IsNormalizedAndReturned()
    {
        var handler = new StubHandler(_ => GroqResponse(
            """{"communeStampDetected":true,"dateDetected":true,"dateText":"28 Octo 2024","normalizedDate":"28/10/2024","confidence":0.95,"evidence":"date rouge dans le tampon"}"""));
        var result = await Service(handler).VerifyStampDateAsync(new byte[] { 1, 2, 3 }, "2024-10");

        Assert.NotNull(result);
        Assert.True(result!.DateDetected);
        Assert.True(result.CommuneStampDetected);
        Assert.Equal("2024-10-28", result.NormalizedDate);
        Assert.Equal(0.95, result.Confidence, 3);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ImpossibleDate_IsRejected_NeverInvented()
    {
        var handler = new StubHandler(_ => GroqResponse(
            """{"communeStampDetected":true,"dateDetected":true,"dateText":"31 Fev 2024","normalizedDate":"31/02/2024","confidence":0.9,"evidence":"?"}"""));
        var result = await Service(handler).VerifyStampDateAsync(new byte[] { 1 }, null);

        Assert.NotNull(result);
        Assert.False(result!.DateDetected);
        Assert.Null(result.NormalizedDate);
    }

    [Fact]
    public async Task FencedJson_IsParsed()
    {
        var handler = new StubHandler(_ => GroqResponse(
            "```json\n{\"communeStampDetected\":false,\"dateDetected\":false,\"dateText\":null,\"normalizedDate\":null,\"confidence\":0.2,\"evidence\":\"illisible\"}\n```"));
        var result = await Service(handler).VerifyStampDateAsync(new byte[] { 1 }, null);

        Assert.NotNull(result);
        Assert.False(result!.DateDetected);
        Assert.Null(result.NormalizedDate);
    }

    [Fact]
    public async Task HttpError_ReturnsNull()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.Null(await Service(handler).VerifyStampDateAsync(new byte[] { 1 }, null));
    }

    [Fact]
    public async Task WithoutApiKey_ReturnsNull_AndDoesNotCallApi()
    {
        var previous = Environment.GetEnvironmentVariable("GROQ_API_KEY");
        Environment.SetEnvironmentVariable("GROQ_API_KEY", null);
        try
        {
            var handler = new StubHandler(_ => GroqResponse("{}"));
            var service = Service(handler, apiKey: "");
            Assert.False(service.IsConfigured);
            Assert.Null(await service.VerifyStampDateAsync(new byte[] { 1 }, null));
            Assert.Equal(0, handler.Calls);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GROQ_API_KEY", previous);
        }
    }

    // ---------- helpers ----------

    private static GroqVisionDateService Service(StubHandler handler, string apiKey = "test-key")
    {
        var http = new HttpClient(handler);
        var options = Options.Create(new VisionOptions
        {
            ApiKey = apiKey,
            BaseUrl = "https://api.example.invalid/openai/v1",
            Model = "qwen/qwen3.8-27b",
            TimeoutSeconds = 5,
        });
        return new GroqVisionDateService(http, options, new FrenchDateParser(), NullLogger<GroqVisionDateService>.Instance);
    }

    private static HttpResponseMessage GroqResponse(string modelContent)
    {
        var body = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { role = "assistant", content = modelContent } } },
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public int Calls { get; private set; }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_respond(request));
        }
    }
}
