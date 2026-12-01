using DigitalVault.BLL.DTOs.Handover;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/legal-verifications")]
public class LegalVerificationsController : ControllerBase
{
    private readonly ILegalVerificationService _legalVerificationService;

    public LegalVerificationsController(ILegalVerificationService legalVerificationService)
    {
        _legalVerificationService = legalVerificationService;
    }

    [HttpGet("requests")]
    [ProducesResponseType(typeof(List<HandoverRequestSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetQueue([FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _legalVerificationService.GetQueueAsync(status, cancellationToken);
        return Ok(result);
    }

    [HttpGet("requests/{requestId:int}")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRequestDetail(int requestId, CancellationToken cancellationToken)
    {
        var result = await _legalVerificationService.GetRequestDetailAsync(requestId, cancellationToken);
        return Ok(result);
    }

    [HttpGet("requests/{requestId:int}/documents/{documentId:int}/download")]
    public async Task<IActionResult> DownloadDocument(int requestId, int documentId, CancellationToken cancellationToken)
    {
        var file = await _legalVerificationService.DownloadDocumentAsync(requestId, documentId, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost("requests/{requestId:int}/approve")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(
        int requestId,
        [FromBody] ApproveHandoverRequestDto? dto,
        CancellationToken cancellationToken)
    {
        var result = await _legalVerificationService.ApproveAsync(requestId, dto ?? new ApproveHandoverRequestDto(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("requests/{requestId:int}/reject")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(
        int requestId,
        [FromBody] LegalDecisionCommentDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _legalVerificationService.RejectAsync(requestId, dto, cancellationToken);
        return Ok(result);
    }

    [HttpPost("requests/{requestId:int}/request-additional-information")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestAdditionalInformation(
        int requestId,
        [FromBody] LegalDecisionCommentDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _legalVerificationService.RequestAdditionalInfoAsync(requestId, dto, cancellationToken);
        return Ok(result);
    }
}
