using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api")]
public class BeneficiaryAssignmentsController : ControllerBase
{
    private readonly IBeneficiaryAssignmentService _assignmentService;

    public BeneficiaryAssignmentsController(IBeneficiaryAssignmentService assignmentService)
    {
        _assignmentService = assignmentService;
    }

    [HttpGet("assets/{assetId:int}/beneficiaries")]
    [ProducesResponseType(typeof(AssetBeneficiariesResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByAsset(int assetId, [FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _assignmentService.GetByAssetIdAsync(assetId, status, cancellationToken);
        return Ok(result);
    }

    [HttpPost("assets/{assetId:int}/beneficiaries")]
    [ProducesResponseType(typeof(BeneficiaryAssignmentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        int assetId,
        [FromBody] CreateBeneficiaryAssignmentRequestDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _assignmentService.CreateAsync(assetId, dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("beneficiary-assignments/{assignmentId:int}")]
    [ProducesResponseType(typeof(BeneficiaryAssignmentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        int assignmentId,
        [FromBody] UpdateBeneficiaryAssignmentRequestDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _assignmentService.UpdateAsync(assignmentId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("beneficiary-assignments/{assignmentId:int}/revoke")]
    [ProducesResponseType(typeof(BeneficiaryAssignmentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Revoke(int assignmentId, CancellationToken cancellationToken)
    {
        var revoked = await _assignmentService.RevokeAsync(assignmentId, cancellationToken);
        return Ok(revoked);
    }
}
