using DigitalVault.BLL.DTOs.Handover;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/executor/handover-requests")]
public class ExecutorHandoverRequestsController : ControllerBase
{
    private readonly IExecutorHandoverService _executorHandoverService;

    public ExecutorHandoverRequestsController(IExecutorHandoverService executorHandoverService)
    {
        _executorHandoverService = executorHandoverService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<HandoverRequestSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyRequests([FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _executorHandoverService.GetMyRequestsAsync(status, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{requestId:int}")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRequestDetail(int requestId, CancellationToken cancellationToken)
    {
        var result = await _executorHandoverService.GetMyRequestDetailAsync(requestId, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{requestId:int}/documents")]
    [ProducesResponseType(typeof(List<HandoverDocumentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDocuments(int requestId, CancellationToken cancellationToken)
    {
        var result = await _executorHandoverService.GetDocumentsAsync(requestId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{requestId:int}/documents")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(HandoverDocumentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> UploadDocument(
        int requestId,
        IFormFile file,
        [FromForm] bool encrypt = true,
        CancellationToken cancellationToken = default)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { statusCode = 400, message = "Uploaded file is required and cannot be empty." });
        }

        await using var stream = file.OpenReadStream();
        var result = await _executorHandoverService.UploadDocumentAsync(
            requestId,
            stream,
            file.FileName,
            encrypt,
            cancellationToken);

        return CreatedAtAction(
            nameof(DownloadDocument),
            new { requestId, documentId = result.HandoverDocumentId },
            result);
    }

    [HttpGet("{requestId:int}/documents/{documentId:int}/download")]
    public async Task<IActionResult> DownloadDocument(int requestId, int documentId, CancellationToken cancellationToken)
    {
        var file = await _executorHandoverService.DownloadDocumentAsync(requestId, documentId, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpDelete("{requestId:int}/documents/{documentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteDocument(int requestId, int documentId, CancellationToken cancellationToken)
    {
        await _executorHandoverService.DeleteDocumentAsync(requestId, documentId, cancellationToken);
        return NoContent();
    }

    [HttpPost("{requestId:int}/submit")]
    [ProducesResponseType(typeof(HandoverRequestDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitRequest(int requestId, CancellationToken cancellationToken)
    {
        var result = await _executorHandoverService.SubmitRequestAsync(requestId, cancellationToken);
        return Ok(result);
    }
}
