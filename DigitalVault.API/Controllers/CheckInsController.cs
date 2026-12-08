using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/check-ins")]
public class CheckInsController : ControllerBase
{
    private readonly ICheckInService _checkInService;

    public CheckInsController(ICheckInService checkInService)
    {
        _checkInService = checkInService;
    }

    [HttpGet("me")]
    [ProducesResponseType(typeof(CheckInStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyStatus(CancellationToken cancellationToken)
    {
        var result = await _checkInService.GetMyStatusAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("ping")]
    [ProducesResponseType(typeof(CheckInPingResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Ping(CancellationToken cancellationToken)
    {
        var result = await _checkInService.PingAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPut("config")]
    [ProducesResponseType(typeof(CheckInStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateConfig([FromBody] UpdateCheckInConfigDto dto, CancellationToken cancellationToken)
    {
        var result = await _checkInService.UpdateConfigAsync(dto, cancellationToken);
        return Ok(result);
    }

    [HttpPost("pause")]
    [ProducesResponseType(typeof(CheckInStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Pause(CancellationToken cancellationToken)
    {
        var result = await _checkInService.PauseAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("resume")]
    [ProducesResponseType(typeof(CheckInStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Resume(CancellationToken cancellationToken)
    {
        var result = await _checkInService.ResumeAsync(cancellationToken);
        return Ok(result);
    }
}
