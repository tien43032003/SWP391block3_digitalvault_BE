using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/handover-requests")]
public class HandoverRequestsController : ControllerBase
{
    private readonly IHandoverRequestService _handoverService;

    public HandoverRequestsController(IHandoverRequestService handoverService)
    {
        _handoverService = handoverService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<HandoverRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] int? vaultId, [FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _handoverService.GetMyRequestsAsync(vaultId, status, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{requestId:int}")]
    [ProducesResponseType(typeof(HandoverRequestDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(int requestId, CancellationToken cancellationToken)
    {
        var result = await _handoverService.GetByIdAsync(requestId, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(HandoverRequestDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateDraft([FromBody] CreateHandoverRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await _handoverService.CreateDraftAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { requestId = created.RequestId }, created);
    }

    [HttpPatch("{requestId:int}/cancel")]
    [ProducesResponseType(typeof(HandoverRequestDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(int requestId, CancellationToken cancellationToken)
    {
        var cancelled = await _handoverService.CancelAsync(requestId, cancellationToken);
        return Ok(cancelled);
    }
}
