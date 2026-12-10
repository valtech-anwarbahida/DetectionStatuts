using DetectionStatuts.Api.DTOs;
using DetectionStatuts.Api.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace DetectionStatuts.Api.Controllers;

[ApiController]
[Route("api/results")]
public sealed class ResultsController : ControllerBase
{
    private readonly IDocumentService _documents;

    public ResultsController(IDocumentService documents) => _documents = documents;

    /// <summary>Valide (ou invalide) une date extraite, avec correction manuelle optionnelle.</summary>
    [HttpPut("{id:int}/validate")]
    public async Task<ActionResult<DateExtractionDto>> Validate(int id, [FromBody] ValidateResultDto dto, CancellationToken cancellationToken)
    {
        var result = await _documents.ValidateAsync(id, dto.IsValidated, dto.CorrectedDate, cancellationToken);
        return result is null ? NotFound() : Ok(DateExtractionDto.FromEntity(result));
    }
}
