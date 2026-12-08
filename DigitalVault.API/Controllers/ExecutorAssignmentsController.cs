using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Authorize]
[Route("api/executor-assignments")]
public class ExecutorAssignmentsController : ControllerBase
{
    private readonly IExecutorAssignmentService _executorAssignmentService;

    public ExecutorAssignmentsController(IExecutorAssignmentService executorAssignmentService)
    {
        _executorAssignmentService = executorAssignmentService;
    }

    [HttpGet("me")]
    [ProducesResponseType(typeof(IReadOnlyList<ExecutorAssignmentDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyAssignments(CancellationToken cancellationToken)
    {
        var result = await _executorAssignmentService.GetMyAssignmentsAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("{assignmentId:int}/accept")]
    [ProducesResponseType(typeof(ExecutorAssignmentDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(int assignmentId, CancellationToken cancellationToken)
    {
        var result = await _executorAssignmentService.AcceptAssignmentAsync(assignmentId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{assignmentId:int}/decline")]
    [ProducesResponseType(typeof(ExecutorAssignmentDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Decline(
        int assignmentId,
        [FromBody] DeclineExecutorAssignmentDto? dto,
        CancellationToken cancellationToken)
    {
        var result = await _executorAssignmentService.DeclineAssignmentAsync(
            assignmentId,
            dto ?? new DeclineExecutorAssignmentDto(),
            cancellationToken);
        return Ok(result);
    }

    [HttpPut("{assignmentId:int}/terms")]
    [ProducesResponseType(typeof(ExecutorAssignmentDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateTerms(
        int assignmentId,
        [FromBody] UpdateExecutorAssignmentTermsDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _executorAssignmentService.UpdateTermsAsync(assignmentId, dto, cancellationToken);
        return Ok(result);
    }

    [HttpGet("me/benefits")]
    [ProducesResponseType(typeof(IReadOnlyList<ExecutorBenefitDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyBenefits(CancellationToken cancellationToken)
    {
        var result = await _executorAssignmentService.GetMyBenefitsAsync(cancellationToken);
        return Ok(result);
    }
}
