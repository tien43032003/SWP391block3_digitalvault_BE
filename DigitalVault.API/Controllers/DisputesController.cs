using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public class DisputesController : ControllerBase
{
    private readonly IDisputeService _disputeService;

    public DisputesController(IDisputeService disputeService)
    {
        _disputeService = disputeService;
    }

    [HttpGet("handover-requests/{requestId:int}/disputes")]
    [ProducesResponseType(typeof(IReadOnlyList<HandoverDisputeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByRequest(int requestId, CancellationToken cancellationToken)
    {
        var result = await _disputeService.GetByRequestIdAsync(requestId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("handover-requests/{requestId:int}/disputes")]
    [ProducesResponseType(typeof(HandoverDisputeDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> RaiseDispute(
        int requestId,
        [FromBody] CreateDisputeRequestDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _disputeService.RaiseDisputeAsync(requestId, dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("disputes/{disputeId:int}/votes")]
    [ProducesResponseType(typeof(HandoverDisputeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CastVote(
        int disputeId,
        [FromBody] CastDisputeVoteRequestDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _disputeService.CastVoteAsync(disputeId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("disputes/{disputeId:int}/resolve")]
    [ProducesResponseType(typeof(HandoverDisputeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Resolve(
        int disputeId,
        [FromBody] ResolveDisputeRequestDto dto,
        CancellationToken cancellationToken)
    {
        var resolved = await _disputeService.ResolveDisputeAsync(disputeId, dto, cancellationToken);
        return Ok(resolved);
    }
}
