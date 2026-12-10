using DetectionStatuts.Api.Data;
using DetectionStatuts.Api.Services;
using DetectionStatuts.Api.Services.Interfaces;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Usage local sans comptes (décision Phase 1 validée) : pas d'authentification en v1.
// Point d'extension futur : JWT via builder.Services.AddAuthentication(...) ici.

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Options du Core
builder.Services.Configure<PdfOptions>(builder.Configuration.GetSection(PdfOptions.SectionName));
builder.Services.Configure<OcrOptions>(builder.Configuration.GetSection(OcrOptions.SectionName));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.SectionName));

// Pipeline Core (dernière page -> détection -> OCR -> date), réutilisé par le prototype.
builder.Services.AddScoped<IPdfProcessingService, PdfProcessingService>();
builder.Services.AddScoped<ILastPageProcessingService, LastPageProcessingService>();
builder.Services.AddScoped<IImageProcessingService, ImageProcessingService>();
builder.Services.AddScoped<IImageOrientationService, ImageOrientationService>();
builder.Services.AddScoped<IOcrPreprocessingService, OcrPreprocessingService>();
builder.Services.AddScoped<ITextNormalizationService, TextNormalizationService>();
// Moteur OCR configurable (Ocr:Engine) :
//  - Tesseract (défaut) : arabe + français ;
//  - Paddle          : PaddleOCR (modèles PP-OCR, chinois+anglais) ;
//  - Hybrid          : Paddle pour le latin, Tesseract pour l'arabe (meilleur des deux).
var ocrEngine = (builder.Configuration["Ocr:Engine"] ?? "Tesseract").ToLowerInvariant();
switch (ocrEngine)
{
    case "paddle":
        builder.Services.AddSingleton<IOcrService, PaddleOcrService>();
        break;
    case "hybrid":
        builder.Services.AddSingleton<IOcrService>(sp => new RoutingOcrService(
            new OcrService(sp.GetRequiredService<IOptions<OcrOptions>>(), sp.GetRequiredService<ILogger<OcrService>>()),
            new PaddleOcrService(sp.GetRequiredService<IOptions<OcrOptions>>(), sp.GetRequiredService<ILogger<PaddleOcrService>>())));
        break;
    default:
        builder.Services.AddSingleton<IOcrService, OcrService>(); // ThreadLocal engines : thread-safe
        break;
}
builder.Services.AddScoped<IArabicTextNormalizationService, ArabicTextNormalizationService>();
builder.Services.AddScoped<ITextNormalizationService, TextNormalizationService>();
builder.Services.AddScoped<IFrenchDateParser, FrenchDateParser>();
builder.Services.AddScoped<IDateOrientationService, DateOrientationService>();
builder.Services.AddScoped<IDateRegionDetectionService, DateRegionDetectionService>();
builder.Services.AddScoped<IDateRecognitionService, DateRecognitionService>();
builder.Services.AddScoped<IPageDateExtractionService, PageDateExtractionService>();
builder.Services.AddScoped<IDocumentImageService, DocumentImageService>();
builder.Services.AddScoped<IStampDetectionService, StampDetectionService>();
builder.Services.AddScoped<IDateExtractionService, DateExtractionService>();
builder.Services.AddScoped<IDateSelectionService, DateSelectionService>();

// Vérification Vision (Groq) : optionnelle, activée seulement si une clé est fournie
// (Vision:ApiKey ou variable d'environnement GROQ_API_KEY). Jamais exposée au frontend.
builder.Services.Configure<VisionOptions>(builder.Configuration.GetSection(VisionOptions.SectionName));
builder.Services.AddHttpClient<IVisionDateVerificationService, GroqVisionDateService>();

// Api
builder.Services.AddScoped<IDocumentService, DocumentService>();

// CORS : frontend Next.js local uniquement.
var frontendOrigins = builder.Configuration.GetSection("Cors:FrontendOrigins").Get<string[]>()
    ?? new[] { "http://localhost:3000" };
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(frontendOrigins).AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// Préchauffage des moteurs Tesseract par thread du pool (ThreadLocal) : le premier document
// ne paie plus la création des modèles ara/fra (plusieurs secondes) pendant sa requête.
// En mode Paddle pur, rien à préchauffer (les moteurs Paddle se chargent à la première lecture).
var warmLanguages = ocrEngine switch
{
    "paddle" => Array.Empty<string>(),
    "hybrid" => new[] { "ara+fra" }, // seul Tesseract est utilisé (arabe)
    _ => new[] { "ara+fra", "fra", "ara" },
};
if (warmLanguages.Length > 0)
{
    try
    {
        using var scope = app.Services.CreateScope();
        var ocrWarm = scope.ServiceProvider.GetRequiredService<IOcrService>();
        using var tiny = new OpenCvSharp.Mat(50, 200, OpenCvSharp.MatType.CV_8UC3, new OpenCvSharp.Scalar(255, 255, 255));
        OpenCvSharp.Cv2.ImEncode(".png", tiny, out var tinyBytes);
        System.Threading.Tasks.Parallel.For(0, Environment.ProcessorCount, _ =>
        {
            foreach (var lang in warmLanguages)
            {
                try { ocrWarm.Recognize(tinyBytes, lang, "11"); } catch { /* préchauffage best-effort */ }
            }
        });
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Préchauffage OCR ignoré.");
    }
}

app.UseCors("Frontend");
app.MapControllers();
app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
