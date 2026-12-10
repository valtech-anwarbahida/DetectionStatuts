using DetectionStatuts.Api.DTOs;
using DetectionStatuts.Api.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace DetectionStatuts.Api.Controllers;

[ApiController]
[Route("api/documents")]
public sealed class DocumentsController : ControllerBase
{
    private readonly IDocumentService _documents;
    private readonly ILogger<DocumentsController> _logger;

    public DocumentsController(IDocumentService documents, ILogger<DocumentsController> logger)
    {
        _documents = documents; _logger = logger;
    }

    /// <summary>Import d'un PDF (validation type/taille/en-tête côté service/Core).</summary>
    [HttpPost("upload")]
    [RequestSizeLimit(21 * 1024 * 1024)]
    public async Task<ActionResult<DocumentResultDto>> Upload([FromForm] DocumentUploadDto dto, CancellationToken cancellationToken)
    {
        if (dto.File is null || dto.File.Length == 0)
            return BadRequest("Aucun fichier PDF fourni.");
        if (!string.Equals(Path.GetExtension(dto.File.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Seuls les fichiers .pdf sont acceptés.");
        try
        {
            using var ms = new MemoryStream();
            await dto.File.CopyToAsync(ms, cancellationToken);
            var document = await _documents.UploadAsync(dto.File.FileName, ms.ToArray(), cancellationToken);
            var result = DocumentResultDto.FromEntity(document, includeResults: false);
            return CreatedAtAction(nameof(GetById), new { id = document.Id }, result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>Lance l'analyse de la DERNIÈRE page (détection tampon commune + date).</summary>
    /// <param name="force">true = recalcul complet même si le document n'a pas changé.</param>
    [HttpPost("{id:int}/process")]
    public async Task<ActionResult<DocumentResultDto>> Process(int id, [FromQuery] bool force, CancellationToken cancellationToken)
    {
        try
        {
            var document = await _documents.ProcessAsync(id, force, cancellationToken);
            if (document is null) return NotFound();
            return Ok(DocumentResultDto.FromEntity(document));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(ex.Message);
        }
    }

    /// <summary>
    /// Sélection manuelle d'un tampon candidat (« Valider ») : enregistre la sélection puis
    /// lance immédiatement l'extraction OCR de la date de CE tampon uniquement.
    /// 404 si le document est introuvable ou si le tampon n'appartient pas à ce document.
    /// </summary>
    [HttpPost("{id:int}/stamps/{stampId:int}/validate")]
    public async Task<ActionResult<StampValidationResultDto>> ValidateStamp(int id, int stampId, CancellationToken cancellationToken)
    {
        var result = await _documents.ValidateStampAsync(id, stampId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Lit la date visible DANS le tampon (sans enregistrer de sélection, sans repli page).
    /// </summary>
    [HttpPost("{id:int}/stamps/{stampId:int}/extract-date")]
    public async Task<ActionResult<StampValidationResultDto>> ExtractStampDate(int id, int stampId, CancellationToken cancellationToken)
    {
        var result = await _documents.PreviewStampDateAsync(id, stampId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DocumentResultDto>>> List(CancellationToken cancellationToken)
    {
        var documents = await _documents.ListAsync(cancellationToken);
        return Ok(documents.Select(d => DocumentResultDto.FromEntity(d, includeResults: false)).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DocumentResultDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var document = await _documents.GetAsync(id, includeResults: true, cancellationToken);
        return document is null ? NotFound() : Ok(DocumentResultDto.FromEntity(document));
    }

    [HttpGet("{id:int}/results")]
    public async Task<ActionResult<DocumentResultDto>> Results(int id, CancellationToken cancellationToken)
        => await GetById(id, cancellationToken);

    /// <summary>Image PNG de la dernière page rendue (300 DPI).</summary>
    [HttpGet("{id:int}/last-page")]
    public async Task<IActionResult> LastPage(int id, CancellationToken cancellationToken)
    {
        var path = await _documents.GetLastPageImagePathAsync(id, cancellationToken);
        return path is null ? NotFound() : PhysicalFile(path, "image/png");
    }

    /// <summary>Image recadrée d'un tampon détecté.</summary>
    [HttpGet("{id:int}/stamps/{stampId:int}/crop")]
    public async Task<IActionResult> StampCrop(int id, int stampId, CancellationToken cancellationToken)
    {
        var path = await _documents.GetStampCropPathAsync(id, stampId, cancellationToken);
        return path is null ? NotFound() : PhysicalFile(path, "image/png");
    }

    /// <summary>Image de la zone de date détectée (redressée, variante gagnante).</summary>
    [HttpGet("{id:int}/dates/{dateId:int}/crop")]
    public async Task<IActionResult> DateCrop(int id, int dateId, CancellationToken cancellationToken)
    {
        var path = await _documents.GetDateCropPathAsync(id, dateId, cancellationToken);
        return path is null ? NotFound() : PhysicalFile(path, "image/png");
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _documents.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }
}
