using DetectionStatuts.Api.Data;
using DetectionStatuts.Api.DTOs;
using DetectionStatuts.Api.Helpers;
using DetectionStatuts.Api.Models;
using DetectionStatuts.Api.Services.Interfaces;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DetectionStatuts.Api.Services;

/// <summary>
/// Service documentaire : upload validé, traitement de la DERNIÈRE page via le Core,
/// persistance EF + fichiers (PDF, page rendue, crops) sous Storage. Aucune date n'est
/// produite sans cible au-dessus des seuils : bascule en ManualReviewRequired/NoStampFound.
/// </summary>
public sealed class DocumentService : IDocumentService
{
    private readonly ApplicationDbContext _db;
    private readonly IPdfProcessingService _pdf;
    private readonly ILastPageProcessingService _lastPage;
    private readonly IStampDetectionService _stamps;
    private readonly IDateExtractionService _dates;
    private readonly IDateSelectionService _dateSelection;
    private readonly IDateRecognitionService _dateRecognition;
    private readonly IPageDateExtractionService _pageDates;
    private readonly IVisionDateVerificationService _vision;
    private readonly IDocumentImageService _documentImages;
    private readonly OcrOptions _ocrOptions;
    private readonly PdfOptions _pdfOptions;
    private readonly string _storageRoot;
    private readonly ILogger<DocumentService> _logger;

    public DocumentService(
        ApplicationDbContext db,
        IPdfProcessingService pdf,
        ILastPageProcessingService lastPage,
        IStampDetectionService stamps,
        IDateExtractionService dates,
        IDateSelectionService dateSelection,
        IDateRecognitionService dateRecognition,
        IPageDateExtractionService pageDates,
        IVisionDateVerificationService vision,
        IDocumentImageService documentImages,
        IOptions<OcrOptions> ocrOptions,
        IOptions<PdfOptions> pdfOptions,
        IOptions<StorageOptions> storageOptions,
        IWebHostEnvironment environment,
        ILogger<DocumentService> logger)
    {
        _db = db; _pdf = pdf; _lastPage = lastPage; _stamps = stamps; _dates = dates;
        _dateSelection = dateSelection;
        _dateRecognition = dateRecognition; _documentImages = documentImages;
        _pageDates = pageDates; _vision = vision;
        _ocrOptions = ocrOptions.Value; _pdfOptions = pdfOptions.Value;
        _storageRoot = StoragePathHelper.ResolveRoot(storageOptions.Value.RootPath, environment.ContentRootPath);
        _logger = logger;
    }

    /// <summary>Résultat de date final d'un tampon cible (300 DPI, ou haute résolution si meilleur).</summary>
    private sealed class FinalDate
    {
        public required bool Found { get; init; }
        public DateOnly? Date { get; init; }
        public required string RawText { get; init; }
        public required double Confidence { get; init; }
        public double? Angle { get; init; }
        public string? Config { get; init; }
        public DetectionStatuts.Core.Models.ImageRect? Region { get; init; }
        public byte[]? RegionCrop { get; init; }
        // Date partielle mois+année (jour illisible) — jamais convertie en date complète.
        public string? PartialDate { get; set; }
        public int? PartialMonth { get; set; }
        public int? PartialYear { get; set; }
        public string? PartialRawText { get; set; }
        public double PartialConfidence { get; set; }
    }

    /// <summary>Élargit un rectangle de marge relative, borné à l'image source (300 DPI).</summary>
    private static DetectionStatuts.Core.Models.ImageRect ExpandRect(DetectionStatuts.Core.Models.ImageRect rect, double marginRatio, int imageWidth, int imageHeight)
    {
        var mx = (int)(rect.Width * marginRatio);
        var my = (int)(rect.Height * marginRatio);
        var x0 = Math.Clamp(rect.X - mx, 0, Math.Max(0, imageWidth - 1));
        var y0 = Math.Clamp(rect.Y - my, 0, Math.Max(0, imageHeight - 1));
        var x1 = Math.Clamp(rect.Right + mx, x0 + 1, imageWidth);
        var y1 = Math.Clamp(rect.Bottom + my, y0 + 1, imageHeight);
        return new DetectionStatuts.Core.Models.ImageRect(x0, y0, x1 - x0, y1 - y0);
    }

    public async Task<Document> UploadAsync(string originalFileName, byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        if (pdfBytes is null || pdfBytes.Length == 0)
            throw new ArgumentException("Fichier PDF vide.", nameof(pdfBytes));
        var totalPages = _pdf.GetPageCount(pdfBytes); // valide aussi l'en-tête %PDF-
        var now = DateTimeOffset.UtcNow;
        var safeName = Path.GetFileName(originalFileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "document.pdf";
        var relativeDir = $"documents/{now:yyyy}/{now:MM}";
        var relativePath = $"{relativeDir}/{Guid.NewGuid():N}.pdf";
        var absolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        await File.WriteAllBytesAsync(absolute, pdfBytes, cancellationToken);

        var document = new Document
        {
            FileName = safeName,
            FilePath = relativePath,
            TotalPages = totalPages,
            AnalyzedPageNumber = totalPages, // règle : dernière page uniquement
            UploadDate = now,
            Status = DocumentStatus.Uploaded,
            FileSizeBytes = pdfBytes.Length,
        };
        _db.Documents.Add(document);
        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Document {Id} importé ({Pages} pages, dernière analysée).", document.Id, totalPages);
        return document;
    }

    public async Task<Document?> ProcessAsync(int documentId, bool force = false, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents
            .Include(d => d.DetectedStamps).Include(d => d.ExtractedDates)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null) return null;
        if (document.Status == DocumentStatus.Processing)
            throw new InvalidOperationException("Traitement déjà en cours pour ce document.");

        // Relance instantanée : si ce document a déjà été analysé et que ni le PDF ni la page
        // rendue n'ont changé depuis, on réutilise les résultats enregistrés (< 1 s, aucun OCR).
        // `force = true` (query ?force=true) impose un recalcul complet.
        if (!force && document.Status is DocumentStatus.Completed or DocumentStatus.ManualReviewRequired or DocumentStatus.NoStampFound)
        {
            var pdfPath = StoragePathHelper.ResolveUnderRoot(_storageRoot, document.FilePath);
            var renderedPath = StoragePathHelper.ResolveUnderRoot(
                _storageRoot,
                $"{Path.GetDirectoryName(document.FilePath)?.Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(document.FilePath)}-lastpage.png");
            if (File.Exists(pdfPath) && File.Exists(renderedPath)
                && File.GetLastWriteTimeUtc(renderedPath) >= File.GetLastWriteTimeUtc(pdfPath))
            {
                _logger.LogInformation(
                    "Document {Id} inchangé depuis la dernière analyse : résultats réutilisés (relance instantanée).",
                    documentId);
                return await GetAsync(documentId, includeResults: true, cancellationToken);
            }
        }

        document.Status = DocumentStatus.Processing;
        document.StartedAt = DateTimeOffset.UtcNow;
        document.CompletedAt = null;
        document.ErrorMessage = null;
        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            var pdfAbsolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, document.FilePath);
            var pdfBytes = await File.ReadAllBytesAsync(pdfAbsolute, cancellationToken);

            // CORE : seule la dernière page est rendue puis transmise à la détection.
            // Si la page déjà rendue correspond au PDF courant, on la réutilise (le rendu est
            // déterministe) : seules les étapes d'analyse doivent être refaites sur un force.
            var lastPageRelative = $"{Path.GetDirectoryName(document.FilePath)?.Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(document.FilePath)}-lastpage.png";
            var lastPageAbsolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, lastPageRelative);
            DetectionStatuts.Core.Models.LastPageImage lastPage;
            if (document.TotalPages > 0 && File.Exists(lastPageAbsolute)
                && File.GetLastWriteTimeUtc(lastPageAbsolute) >= File.GetLastWriteTimeUtc(pdfAbsolute))
            {
                var png = await File.ReadAllBytesAsync(lastPageAbsolute, cancellationToken);
                var (pw, ph) = PngSize(png);
                lastPage = new DetectionStatuts.Core.Models.LastPageImage
                {
                    PngBytes = png, Width = pw, Height = ph,
                    TotalPages = document.TotalPages, PageNumber = document.AnalyzedPageNumber,
                };
            }
            else
            {
                lastPage = await _lastPage.ProcessAsync(pdfBytes, cancellationToken);
                document.TotalPages = lastPage.TotalPages;
                document.AnalyzedPageNumber = lastPage.PageNumber;
                await File.WriteAllBytesAsync(lastPageAbsolute, lastPage.PngBytes, cancellationToken);
            }

            // OCR « date du document » démarré en parallèle de la détection : il ne sert qu'en
            // repli si le tampon identifié ne porte aucune date, mais le lancer maintenant évite
            // d'ajouter ~1,5 s au budget temps du traitement.
            var pageDateTask = System.Threading.Tasks.Task.Run(() =>
            {
                try { return _pageDates.Extract(lastPage.PngBytes); }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Extraction de la date du document échouée (repli ignoré).");
                    return null;
                }
            });

            var docDir = Path.GetDirectoryName(pdfAbsolute)!;

            var candidates = await _stamps.DetectAsync(lastPage.PngBytes, lastPage.PageNumber, cancellationToken);

            // Ré-traitement idempotent : on repart de zéro pour ce document.
            _db.ExtractedDates.RemoveRange(document.ExtractedDates);
            _db.DetectedStamps.RemoveRange(document.DetectedStamps);
            await _db.SaveChangesAsync(cancellationToken);
            document.DetectedStamps.Clear(); document.ExtractedDates.Clear();

            var stampEntities = candidates.Select(c => new DetectedStamp
            {
                DocumentId = document.Id,
                PageNumber = lastPage.PageNumber,
                X = c.Bounds.X, Y = c.Bounds.Y, Width = c.Bounds.Width, Height = c.Bounds.Height,
                ImageWidth = lastPage.Width, ImageHeight = lastPage.Height,
                Confidence = c.Confidence,
                IsTarget = c.IsTarget,
                ScoringDetails = c.ScoringDetails,
            }).ToList();
            _db.DetectedStamps.AddRange(stampEntities);
            await _db.SaveChangesAsync(cancellationToken);

            // Crops persistés pour affichage/audit.
            var stampsDir = Path.Combine(docDir, "stamps");
            Directory.CreateDirectory(stampsDir);
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].CropPngBytes is { Length: > 0 } crop)
                    await File.WriteAllBytesAsync(Path.Combine(stampsDir, $"{stampEntities[i].Id}.png"), crop, cancellationToken);
            }

            // Dates UNIQUEMENT dans les crops des tampons cibles (identification avant extraction).
            // Si plusieurs cibles : une date extraite par cible, sélection par défaut de celle
            // dont la confiance d'extraction est la plus élevée (les autres restent validables).
            // Tentative haute résolution 400 DPI (DateRecognitionService) pour chaque cible
            // sans date fiable à 300 DPI — retenue seulement si meilleure.
            var targetIndexes = candidates
                .Select((c, i) => (c, i))
                .Where(x => x.c.IsTarget)
                .Select(x => x.i)
                .ToList();
            var dateRowEntities = new List<ExtractedDate>();
            var finalDates = new List<FinalDate>();
            if (targetIndexes.Count > 0)
            {
                var dateResults = targetIndexes
                    .Select(i => _dates.ExtractFromTexts(candidates[i].OcrResults))
                    .ToList();
                finalDates = dateResults.Select(d => new FinalDate
                {
                    Found = d.Found, Date = d.Date, RawText = d.RawText, Confidence = d.Confidence,
                }).ToList();

                for (var k = 0; k < targetIndexes.Count; k++)
                {
                    if (finalDates[k].Found && finalDates[k].Confidence >= _ocrOptions.ManualReviewConfidenceThreshold)
                        continue;
                    try
                    {
                        // Rendu direct de la région tampon à 400 DPI (recadrage Pdfium natif).
                        var expanded = ExpandRect(candidates[targetIndexes[k]].Bounds, 0.15, lastPage.Width, lastPage.Height);
                        var hiCrop = _documentImages.RenderRegion(pdfBytes, expanded, _pdfOptions.Dpi, _pdfOptions.DateExtractionDpi);
                        var hi = _dateRecognition.RecognizeDate(hiCrop);
                        finalDates[k] = MergeRecognition(finalDates[k], hi);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Reconnaissance date haute résolution échouée pour une cible.");
                    }
                }

                // Repli « date du document » : uniquement pour les cibles dont le tampon ne porte
                // aucune date complète. L'OCR de page a tourné en parallèle de la détection ; on
                // l'attend toujours ici pour ne pas laisser de tâche orpheline après la requête
                // (elle est déjà terminée en pratique, donc sans surcoût de latence).
                DetectionStatuts.Core.Models.PageDateResult? pageDate = null;
                try { pageDate = await pageDateTask; }
                catch (Exception ex) { _logger.LogDebug(ex, "Date du document indisponible (repli ignoré)."); }
                if (pageDate is not null)
                    for (var k = 0; k < finalDates.Count; k++)
                        finalDates[k] = ApplyPageDateFallback(finalDates[k], pageDate);

                // Vérification Vision (facultative) : seulement pour les cibles encore sans
                // date complète. Jamais une source primaire (confiance plafonnée).
                if (_vision.IsConfigured && finalDates.Any(f => !f.Found))
                {
                    for (var k = 0; k < finalDates.Count; k++)
                    {
                        if (finalDates[k].Found) continue;
                        var visionCrop = candidates[targetIndexes[k]].CropPngBytes;
                        if (visionCrop is not { Length: > 0 }) continue;
                        try
                        {
                            var vision = await _vision.VerifyStampDateAsync(
                                visionCrop, finalDates[k].PartialDate, cancellationToken);
                            finalDates[k] = ApplyVisionFallback(finalDates[k], vision);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Vérification Vision indisponible pour une cible.");
                        }
                    }
                }

                // Sélection finale : uniquement parmi les tampons identifiés comme tampon de
                // la commune, score composite (date × identification), refus si doute.
                var selectionInputs = new List<DetectionStatuts.Core.Models.StampDateCandidate>();
                for (var k = 0; k < targetIndexes.Count; k++)
                {
                    var f = finalDates[k];
                    var stampCandidate = candidates[targetIndexes[k]];
                    selectionInputs.Add(new DetectionStatuts.Core.Models.StampDateCandidate
                    {
                        StampId = stampEntities[targetIndexes[k]].Id,
                        IsCommuneStamp = stampCandidate.IsTarget,
                        StampConfidence = stampCandidate.Confidence,
                        DateConfidence = f.Confidence,
                        HasFullDate = f.Found,
                        Date = f.Date,
                        FromPageFallback = IsPageFallbackSource(f.Config),
                        VisionConfirmsStamp = f.Config?.StartsWith("vision", StringComparison.Ordinal) == true ? true : null,
                        VisionDateConfidence = f.Config?.StartsWith("vision", StringComparison.Ordinal) == true ? f.Confidence : null,
                    });
                }
                var selection = _dateSelection.Select(selectionInputs);
                var selectedLocal = selection.SelectedIndex;
                for (var k = 0; k < targetIndexes.Count; k++)
                {
                    var candidateIndex = targetIndexes[k];
                    var date = finalDates[k];
                    var row = new ExtractedDate
                    {
                        DocumentId = document.Id,
                        StampId = stampEntities[candidateIndex].Id,
                        ExtractedDateValue = date.Found ? date.Date : null,
                        Confidence = date.Confidence,
                        IsValidated = false,
                        IsSelected = selectedLocal == k,
                        ExtractionStatus = date.Found
                            ? ExtractionStatuses.DateDetected
                            : ExtractionStatuses.ManualVerificationRequired,
                        PartialDate = date.Found ? date.Date?.ToString("yyyy-MM") : date.PartialDate,
                        RotationAngle = date.Angle,
                        OcrConfig = date.Config,
                        RegionX = date.Region?.X,
                        RegionY = date.Region?.Y,
                        RegionWidth = date.Region?.Width,
                        RegionHeight = date.Region?.Height,
                    };
                    _db.ExtractedDates.Add(row);
                    dateRowEntities.Add(row);
                }
                if (selectedLocal is int sel)
                {
                    var selectedDate = finalDates[sel];
                    document.Status = selectedDate.Found && selectedDate.Confidence >= _ocrOptions.ManualReviewConfidenceThreshold
                        ? DocumentStatus.Completed
                        : DocumentStatus.ManualReviewRequired;
                }
                else
                {
                    // Aucune date attribuable avec certitude au tampon de la commune : revue manuelle.
                    _logger.LogInformation("Aucune date sélectionnée pour le document {Id} : {Reason}.",
                        document.Id, selection.Reason);
                    document.Status = DocumentStatus.ManualReviewRequired;
                }
            }
            else
            {
                document.Status = DocumentStatus.NoStampFound;
            }
            document.CompletedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            // Crops de zone de date persistés pour visualisation frontend.
            if (dateRowEntities.Count > 0)
            {
                var datesDir = Path.Combine(docDir, "dates");
                Directory.CreateDirectory(datesDir);
                for (var k = 0; k < dateRowEntities.Count; k++)
                {
                    if (finalDates[k].RegionCrop is { Length: > 0 } regionCrop)
                        await File.WriteAllBytesAsync(Path.Combine(datesDir, $"{dateRowEntities[k].Id}.png"), regionCrop, cancellationToken);
                }
            }
            _logger.LogInformation("Document {Id} traité : statut={Status}, {Count} candidats.",
                document.Id, document.Status, candidates.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Échec du traitement du document {Id}.", documentId);
            document.Status = DocumentStatus.Failed;
            document.ErrorMessage = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            document.CompletedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }
        return await GetAsync(documentId, includeResults: true, cancellationToken);
    }

    public async Task<IReadOnlyList<Document>> ListAsync(CancellationToken cancellationToken = default)
        => await _db.Documents.AsNoTracking()
            .OrderByDescending(d => d.UploadDate).ToListAsync(cancellationToken);

    public async Task<Document?> GetAsync(int documentId, bool includeResults = true, CancellationToken cancellationToken = default)
    {
        var query = _db.Documents.AsNoTracking();
        if (includeResults) query = query.Include(d => d.DetectedStamps).Include(d => d.ExtractedDates);
        return await query.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
    }

    public async Task<ExtractedDate?> ValidateAsync(int resultId, bool isValidated, DateOnly? correctedDate, CancellationToken cancellationToken = default)
    {
        var result = await _db.ExtractedDates
            .Include(r => r.Document)
            .FirstOrDefaultAsync(r => r.Id == resultId, cancellationToken);
        if (result is null) return null;
        if (correctedDate.HasValue) result.ExtractedDateValue = correctedDate;
        var now = DateTimeOffset.UtcNow;
        result.IsValidated = isValidated;
        result.IsConfirmed = isValidated;
        result.ValidationDate = now;
        result.ConfirmationDate = isValidated ? now : null;
        if (result.ExtractedDateValue.HasValue)
            result.ExtractionStatus = ExtractionStatuses.DateDetected;
        if (isValidated && result.ExtractedDateValue.HasValue)
            result.PartialDate = result.ExtractedDateValue.Value.ToString("yyyy-MM");
        if (isValidated)
        {
            // Une validation manuelle prime sur la sélection par défaut (confiance).
            var siblings = await _db.ExtractedDates
                .Where(r => r.DocumentId == result.DocumentId)
                .ToListAsync(cancellationToken);
            foreach (var sibling in siblings)
                sibling.IsSelected = sibling.Id == result.Id;
        }
        if (isValidated && result.ExtractedDateValue.HasValue && result.Document.Status == DocumentStatus.ManualReviewRequired)
            result.Document.Status = DocumentStatus.Completed;
        await _db.SaveChangesAsync(cancellationToken);
        return result;
    }

    public Task<StampValidationResultDto?> ValidateStampAsync(int documentId, int stampId, CancellationToken cancellationToken = default)
        => ExtractStampDateCoreAsync(documentId, stampId, markAsSelected: true, allowPageFallback: true, cancellationToken);

    /// <summary>
    /// Lit la date visible DANS le tampon (sans repli sur la page, sans rien enregistrer).
    /// Utilis? par le bouton ? Afficher la date ? : lecture seule, pour voir la date du
    /// tampon avant de le valider. Aucune date n'est inventée ni empruntée ? la page.
    /// </summary>
    public async Task<StampValidationResultDto?> PreviewStampDateAsync(int documentId, int stampId, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.AsNoTracking()
            .Include(d => d.DetectedStamps).Include(d => d.ExtractedDates)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null) return null;
        var stamp = document.DetectedStamps.FirstOrDefault(s => s.Id == stampId);
        if (stamp is null) return null;

        var docRelativeDir = Path.GetDirectoryName(document.FilePath)?.Replace('\\', '/');
        var record = document.ExtractedDates.FirstOrDefault(r => r.StampId == stampId);

        DetectionStatuts.Core.Models.DateRecognitionResult? best = null;
        try
        {
            var pdfAbsolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, document.FilePath);
            var pdfBytes = await File.ReadAllBytesAsync(pdfAbsolute, cancellationToken);
            var expanded = ExpandRect(
                new DetectionStatuts.Core.Models.ImageRect(stamp.X, stamp.Y, stamp.Width, stamp.Height),
                0.15, stamp.ImageWidth, stamp.ImageHeight);
            var hiCrop = _documentImages.RenderRegion(pdfBytes, expanded, _pdfOptions.Dpi, _pdfOptions.DateExtractionDpi);
            best = _dateRecognition.RecognizeDate(hiCrop);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Lecture de la date du tampon {StampId} échouée.", stampId);
        }

        if (best is null || (!best.Found && !best.PartialFound))
        {
            // Repli sur le crop 300 DPI déjà stock?, toujours limit? au tampon lui-même.
            try
            {
                var cropPath = StoragePathHelper.ResolveUnderRoot(_storageRoot, $"{docRelativeDir}/stamps/{stampId}.png");
                if (File.Exists(cropPath))
                {
                    var cropBytes = await File.ReadAllBytesAsync(cropPath, cancellationToken);
                    var rec = _dateRecognition.RecognizeDate(cropBytes);
                    if (best is null || rec.Found || (rec.PartialFound && !best.PartialFound)) best = rec;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "OCR de repli sur le crop du tampon {StampId} ?chou?.", stampId);
            }
        }

        var hasDate = best?.Found ?? false;
        var effectivePartial = hasDate
            ? best!.Date!.Value.ToString("yyyy-MM")
            : best?.PartialFound == true ? best.PartialDate : null;
        var ordered = document.DetectedStamps.OrderByDescending(s => s.Confidence).ToList();
        var rank = ordered.FindIndex(s => s.Id == stampId) + 1;
        if (rank <= 0) rank = 1;
        _logger.LogInformation(
            "Tampon {StampId} (document {DocumentId}, rang {Rank}) : date du tampon affichée (lecture seule), detected={Detected}.",
            stampId, documentId, rank, hasDate);
        return new StampValidationResultDto
        {
            Success = true,
            IsPreview = true,
            SelectedStampId = stamp.Id,
            Candidate = $"Candidate {rank}",
            Rank = rank,
            Confidence = stamp.Confidence,
            DateDetected = hasDate,
            DateId = record?.Id ?? 0,
            ExtractedDate = hasDate ? best!.Date : null,
            FormattedDate = hasDate ? best!.Date!.Value.ToString("dd/MM/yyyy") : null,
            OcrConfidence = best?.Confidence ?? 0,
            Status = hasDate ? ExtractionStatuses.DateDetected : ExtractionStatuses.ManualVerificationRequired,
            HasDateCrop = false,
            IsConfirmed = false,
            ConfirmationDate = null,
            PartialDate = effectivePartial,
            PartialMonth = effectivePartial is { Length: 7 } pd && int.TryParse(pd.AsSpan(5, 2), out var pm) ? pm : null,
            PartialYear = effectivePartial is { Length: 7 } py && int.TryParse(py.AsSpan(0, 4), out var pyy) ? pyy : null,
            PartialFormatted = FormatPartialFr(effectivePartial),
            DateSource = hasDate || effectivePartial is not null ? best?.OcrConfig : null,
        };
    }

    private async Task<StampValidationResultDto?> ExtractStampDateCoreAsync(
        int documentId, int stampId, bool markAsSelected, bool allowPageFallback, CancellationToken cancellationToken)
    {
        var document = await _db.Documents
            .Include(d => d.DetectedStamps).Include(d => d.ExtractedDates)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null) return null;
        var stamp = document.DetectedStamps.FirstOrDefault(s => s.Id == stampId);
        if (stamp is null) return null; // tampon inexistant ou appartenant ? un autre document

        // 1) Sélection manuelle (uniquement sur ? Valider ?) : un seul tampon sélectionné par document.
        //    La confiance du candidat est conservée telle quelle (jamais modifiée).
        if (markAsSelected)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var s in document.DetectedStamps)
            {
                s.IsSelected = s.Id == stampId;
                if (s.IsSelected) s.SelectionDate = now;
            }
            await _db.SaveChangesAsync(cancellationToken);
        }

        var docRelativeDir = Path.GetDirectoryName(document.FilePath)?.Replace('\\', '/');
        var record = document.ExtractedDates.FirstOrDefault(r => r.StampId == stampId);
        var alreadyConfirmed = record is not null
            && (record.IsConfirmed || record.IsValidated)
            && record.ExtractedDateValue.HasValue;
        FinalDate? final = null;

        if (alreadyConfirmed)
        {
            // Date confirmée manuellement : jamais écrasée par un nouvel OCR.
            if (markAsSelected)
            {
                record!.IsSelected = true;
                foreach (var sibling in document.ExtractedDates)
                    if (sibling.Id != record.Id) sibling.IsSelected = false;
                await _db.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            // 2) Extraction ciblée sur CE tampon uniquement (aucune relance de la détection) :
            //    rendu direct de sa zone ? 400 DPI depuis le PDF, puis reconnaissance spécialisée.
            //    Point de départ : une ?ventuelle date déjà trouvée pendant ProcessAsync ne doit
            //    jamais régresser.
            final = record?.ExtractedDateValue is { } existingDate
                ? new FinalDate
                {
                    Found = true, Date = existingDate, RawText = string.Empty, Confidence = record.Confidence,
                    Angle = record.RotationAngle, Config = record.OcrConfig,
                    Region = record.RegionX is { } rx && record.RegionY is { } ry
                        && record.RegionWidth is { } rw && record.RegionHeight is { } rh
                        ? new DetectionStatuts.Core.Models.ImageRect(rx, ry, rw, rh) : null,
                    RegionCrop = null,
                    PartialDate = record.PartialDate,
                }
                : new FinalDate
                {
                    Found = false, Date = null, RawText = string.Empty, Confidence = 0,
                    PartialDate = record?.PartialDate,
                };

            try
            {
                var pdfAbsolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, document.FilePath);
                var pdfBytes = await File.ReadAllBytesAsync(pdfAbsolute, cancellationToken);
                var expanded = ExpandRect(
                    new DetectionStatuts.Core.Models.ImageRect(stamp.X, stamp.Y, stamp.Width, stamp.Height),
                    0.15, stamp.ImageWidth, stamp.ImageHeight);
                var hiCrop = _documentImages.RenderRegion(pdfBytes, expanded, _pdfOptions.Dpi, _pdfOptions.DateExtractionDpi);
                final = MergeRecognition(final, _dateRecognition.RecognizeDate(hiCrop));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Rendu haute résolution ?chou? pour le tampon {StampId} (document {DocumentId}).", stampId, documentId);
            }

            if (!final.Found && final.PartialDate is null)
            {
                // Repli : crop 300 DPI du tampon déjà persist? par ProcessAsync.
                try
                {
                    var cropPath = StoragePathHelper.ResolveUnderRoot(_storageRoot, $"{docRelativeDir}/stamps/{stampId}.png");
                    if (File.Exists(cropPath))
                    {
                        var cropBytes = await File.ReadAllBytesAsync(cropPath, cancellationToken);
                        final = MergeRecognition(final, _dateRecognition.RecognizeDate(cropBytes));
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "OCR de repli sur le crop du tampon {StampId} ?chou?.", stampId);
                }
            }

            if (!final.Found && allowPageFallback)
            {
                // Repli ? date du document ? (mention ? Fait ? ? le ? ? ou date unique de page).
                // Uniquement sur ? Valider ? : ? Afficher la date ? doit montrer la date du tampon
                // lui-même, pas une date lue ailleurs sur la page.
                try
                {
                    var lastPageRelative = $"{docRelativeDir}/{Path.GetFileNameWithoutExtension(document.FilePath)}-lastpage.png";
                    var lastPagePath = StoragePathHelper.ResolveUnderRoot(_storageRoot, lastPageRelative);
                    if (File.Exists(lastPagePath))
                    {
                        var pageBytes = await File.ReadAllBytesAsync(lastPagePath, cancellationToken);
                        final = ApplyPageDateFallback(final, _pageDates.Extract(pageBytes));
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Extraction de la date du document (page) échouée pour le tampon {StampId}.", stampId);
                }
            }

            if (!final.Found && _vision.IsConfigured)
            {
                // Vérification Vision du crop du tampon (jamais une source primaire).
                try
                {
                    var cropForVision = StoragePathHelper.ResolveUnderRoot(_storageRoot, $"{docRelativeDir}/stamps/{stampId}.png");
                    if (File.Exists(cropForVision))
                    {
                        var visionBytes = await File.ReadAllBytesAsync(cropForVision, cancellationToken);
                        final = ApplyVisionFallback(final, await _vision.VerifyStampDateAsync(
                            visionBytes, final.PartialDate, cancellationToken));
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Vérification Vision échouée pour le tampon {StampId}.", stampId);
                }
            }

            // 3) Persistance du résultat d'extraction pour ce tampon.
            if (record is null)
            {
                record = new ExtractedDate { DocumentId = document.Id, StampId = stamp.Id };
                _db.ExtractedDates.Add(record);
                document.ExtractedDates.Add(record);
            }
            if (final.Found) record.ExtractedDateValue = final.Date;
            record.Confidence = final.Found ? final.Confidence : 0;
            record.RotationAngle = final.Angle ?? record.RotationAngle;
            record.OcrConfig = final.Config ?? record.OcrConfig;
            if (final.Region is { } region)
            {
                record.RegionX = region.X; record.RegionY = region.Y;
                record.RegionWidth = region.Width; record.RegionHeight = region.Height;
            }
            if (markAsSelected)
            {
                record.IsSelected = true;
                foreach (var sibling in document.ExtractedDates)
                    if (sibling.Id != record.Id) sibling.IsSelected = false;
            }
            var dateDetected = record.ExtractedDateValue.HasValue;
            record.ExtractionStatus = dateDetected
                ? ExtractionStatuses.DateDetected
                : ExtractionStatuses.ManualVerificationRequired;
            // Partiel mois+année : conserv? tel quel si rien de mieux n'a ?t? lu (jamais de jour invent?).
            record.PartialDate = dateDetected
                ? record.ExtractedDateValue!.Value.ToString("yyyy-MM")
                : final.PartialDate ?? record.PartialDate;
            await _db.SaveChangesAsync(cancellationToken);

            // Crop de la zone de date redressée (visualisation), si produit par la reconnaissance.
            if (final.RegionCrop is { Length: > 0 } regionCrop)
            {
                var datesDir = StoragePathHelper.ResolveUnderRoot(_storageRoot, $"{docRelativeDir}/dates");
                Directory.CreateDirectory(datesDir);
                await File.WriteAllBytesAsync(Path.Combine(datesDir, $"{record.Id}.png"), regionCrop, cancellationToken);
            }
        }

        var ordered = document.DetectedStamps.OrderByDescending(s => s.Confidence).ToList();
        var rank = ordered.FindIndex(s => s.Id == stampId) + 1;
        if (rank <= 0) rank = 1;
        var hasDate = record!.ExtractedDateValue.HasValue;
        var effectivePartial = record.PartialDate
            ?? (hasDate ? record.ExtractedDateValue!.Value.ToString("yyyy-MM") : null);
        var dateCropPath = StoragePathHelper.ResolveUnderRoot(_storageRoot, $"{docRelativeDir}/dates/{record.Id}.png");
        _logger.LogInformation(
            "Tampon {StampId} (document {DocumentId}, rang {Rank}, selected={Selected}) : dateDetected={Detected}.",
            stampId, documentId, rank, markAsSelected, hasDate);
        return new StampValidationResultDto
        {
            Success = true,
            SelectedStampId = stamp.Id,
            Candidate = $"Candidate {rank}",
            Rank = rank,
            Confidence = stamp.Confidence,
            DateDetected = hasDate,
            DateId = record.Id,
            ExtractedDate = record.ExtractedDateValue,
            FormattedDate = record.ExtractedDateValue?.ToString("dd/MM/yyyy"),
            OcrConfidence = record.Confidence,
            Status = hasDate ? ExtractionStatuses.DateDetected : ExtractionStatuses.ManualVerificationRequired,
            HasDateCrop = File.Exists(dateCropPath),
            IsConfirmed = record.IsConfirmed || record.IsValidated,
            ConfirmationDate = record.ConfirmationDate ?? record.ValidationDate,
            PartialDate = effectivePartial,
            PartialMonth = effectivePartial is { Length: 7 } pd && int.TryParse(pd.AsSpan(5, 2), out var pm) ? pm : null,
            PartialYear = effectivePartial is { Length: 7 } py && int.TryParse(py.AsSpan(0, 4), out var pyy) ? pyy : null,
            PartialFormatted = FormatPartialFr(effectivePartial),
            DateSource = hasDate ? record.OcrConfig : null,
        };
    }

    /// <summary>Fusionne une reconnaissance spécialisée dans le résultat courant sans jamais régresser :
    /// une date trouvée ne remplace l'existante que si sa confiance est supérieure ; un fragment
    /// OCR plus long est conservé pour audit/saisie manuelle quand rien n'est trouvé.</summary>
    /// <summary>Dimensions d'un PNG (chunk IHDR) sans dépendance d'image.</summary>
    private static (int Width, int Height) PngSize(byte[] png)
    {
        if (png.Length < 24) throw new InvalidOperationException("PNG invalide.");
        var w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        var h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        return (w, h);
    }

    private static FinalDate MergeRecognition(FinalDate current, DetectionStatuts.Core.Models.DateRecognitionResult rec)
    {
        // Partiel mois+année : suivi indépendant de la date complète (conservé même si la
        // lecture complète gagnante est antérieure — le jour reste à saisir manuellement).
        FinalDate WithPartial(FinalDate f) => new()
        {
            Found = f.Found, Date = f.Date, RawText = f.RawText, Confidence = f.Confidence,
            Angle = f.Angle, Config = f.Config, Region = f.Region, RegionCrop = f.RegionCrop,
            PartialDate = current.PartialDate, PartialMonth = current.PartialMonth,
            PartialYear = current.PartialYear, PartialRawText = current.PartialRawText,
            PartialConfidence = current.PartialConfidence,
        };

        if (rec.PartialFound && (current.PartialDate is null || rec.PartialConfidence > current.PartialConfidence))
        {
            current.PartialDate = rec.PartialDate;
            current.PartialMonth = rec.PartialMonth;
            current.PartialYear = rec.PartialYear;
            current.PartialRawText = rec.PartialRawText;
            current.PartialConfidence = rec.PartialConfidence;
        }
        if (rec.Found && rec.Confidence > current.Confidence)
        {
            return WithPartial(new FinalDate
            {
                Found = true, Date = rec.Date, RawText = rec.RawText, Confidence = rec.Confidence,
                Angle = rec.AngleApplied, Config = rec.OcrConfig, Region = rec.RegionRect, RegionCrop = rec.RegionCropBytes,
            });
        }
        if (!current.Found && rec.RawText.Length > current.RawText.Length)
        {
            return WithPartial(new FinalDate
            {
                Found = false, Date = null, RawText = rec.RawText, Confidence = 0,
                Angle = rec.AngleApplied, Config = rec.OcrConfig, Region = rec.RegionRect, RegionCrop = rec.RegionCropBytes,
            });
        }
        return current;
    }

    /// <summary>Vrai si la date vient du repli « page » et non du tampon lui-même.</summary>
    private static bool IsPageFallbackSource(string? config)
        => config is { } c
           && (c.Contains("date du document", StringComparison.OrdinalIgnoreCase)
               || c.StartsWith("date unique de la page", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Repli Vision (Groq) : n'accepte une date que si elle est réelle et cohérente avec un
    /// éventuel partiel OCR (mois+année identiques). Confiance plafonnée : le modèle est un
    /// avis de vérification, jamais une source automatiquement fiable.
    /// </summary>
    private static FinalDate ApplyVisionFallback(FinalDate current, DetectionStatuts.Core.Models.VisionDateResult? vision)
    {
        if (current.Found || vision is null || !vision.DateDetected || vision.NormalizedDate is null) return current;
        if (!DateOnly.TryParseExact(vision.NormalizedDate, "yyyy-MM-dd", out var date)) return current;
        if (current.PartialDate is { Length: 7 } partial
            && !partial.Equals(date.ToString("yyyy-MM"), StringComparison.Ordinal))
            return current; // un mois déjà lu ne doit pas être remplacé par un autre supposé
        return new FinalDate
        {
            Found = true,
            Date = date,
            RawText = vision.DateText ?? vision.NormalizedDate,
            Confidence = Math.Clamp(vision.Confidence, 0, 1) * 0.6,
            Angle = null,
            Config = "vision (vérification)",
            Region = null,
            RegionCrop = null,
            PartialDate = null,
            PartialMonth = null,
            PartialYear = null,
            PartialRawText = null,
            PartialConfidence = 0,
        };
    }

    /// <summary>
    /// Repli « date du document » (mention « Fait à … le … » ou date unique de la page) quand le
    /// tampon sélectionné ne porte aucune date complète. Une date complète lue dans le tampon
    /// prime toujours ; un partiel mois+année est remplacé par une date complète de page, sinon
    /// conservé tel quel (le jour n'est jamais inventé).
    /// </summary>
    private static FinalDate ApplyPageDateFallback(FinalDate current, DetectionStatuts.Core.Models.PageDateResult page)
    {
        if (current.Found) return current; // une date de tampon prime toujours
        if (page.Found)
        {
            return new FinalDate
            {
                Found = true,
                Date = page.Date,
                RawText = page.RawText,
                Confidence = page.Confidence,
                Angle = null,
                Config = page.Source,
                Region = null,
                RegionCrop = null,
                PartialDate = page.PartialDate,
                PartialMonth = page.PartialMonth,
                PartialYear = page.PartialYear,
                PartialRawText = page.PartialRawText,
                PartialConfidence = page.PartialConfidence,
            };
        }
        if (page.PartialFound && current.PartialDate is null)
        {
            current.PartialDate = page.PartialDate;
            current.PartialMonth = page.PartialMonth;
            current.PartialYear = page.PartialYear;
            current.PartialRawText = page.PartialRawText;
            current.PartialConfidence = page.PartialConfidence;
        }
        return current;
    }

    /// <summary>Libellé français « Octobre 2024 » pour une date partielle yyyy-MM, sinon null.</summary>
    private static string? FormatPartialFr(string? partialDate)
    {
        if (string.IsNullOrWhiteSpace(partialDate)) return null;
        var parts = partialDate.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var year) || !int.TryParse(parts[1], out var month)) return null;
        if (month is < 1 or > 12) return null;
        var name = System.Globalization.CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.MonthNames[month - 1];
        return $"{char.ToUpperInvariant(name[0])}{name[1..]} {year}";
    }

    public async Task<bool> DeleteAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null) return false;
        var pdfRelative = document.FilePath;
        _db.Documents.Remove(document);
        await _db.SaveChangesAsync(cancellationToken);
        try
        {
            var absolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, pdfRelative);
            var dir = Path.GetDirectoryName(absolute);
            if (File.Exists(absolute)) File.Delete(absolute);
            var baseName = Path.GetFileNameWithoutExtension(absolute);
            var lastPage = Path.Combine(dir!, $"{baseName}-lastpage.png");
            if (File.Exists(lastPage)) File.Delete(lastPage);
            var stampsDir = Path.Combine(dir!, "stamps");
            if (Directory.Exists(stampsDir)) Directory.Delete(stampsDir, recursive: true);
            var datesDir = Path.Combine(dir!, "dates");
            if (Directory.Exists(datesDir)) Directory.Delete(datesDir, recursive: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Suppression des fichiers du document {Id} partielle.", documentId);
        }
        return true;
    }

    public async Task<string?> GetLastPageImagePathAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null) return null;
        var relative = $"{Path.GetDirectoryName(document.FilePath)?.Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(document.FilePath)}-lastpage.png";
        var absolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, relative);
        return File.Exists(absolute) ? absolute : null;
    }

    public async Task<string?> GetStampCropPathAsync(int documentId, int stampId, CancellationToken cancellationToken = default)
    {
        var stamp = await _db.DetectedStamps.AsNoTracking()
            .Include(s => s.Document)
            .FirstOrDefaultAsync(s => s.Id == stampId && s.DocumentId == documentId, cancellationToken);
        if (stamp is null) return null;
        var dir = Path.GetDirectoryName(stamp.Document.FilePath)?.Replace('\\', '/');
        var relative = $"{dir}/stamps/{stampId}.png";
        var absolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, relative);
        return File.Exists(absolute) ? absolute : null;
    }

    public async Task<string?> GetDateCropPathAsync(int documentId, int dateId, CancellationToken cancellationToken = default)
    {
        var date = await _db.ExtractedDates.AsNoTracking()
            .Include(d => d.Document)
            .FirstOrDefaultAsync(d => d.Id == dateId && d.DocumentId == documentId, cancellationToken);
        if (date is null) return null;
        var dir = Path.GetDirectoryName(date.Document.FilePath)?.Replace('\\', '/');
        var relative = $"{dir}/dates/{dateId}.png";
        var absolute = StoragePathHelper.ResolveUnderRoot(_storageRoot, relative);
        return File.Exists(absolute) ? absolute : null;
    }
}
