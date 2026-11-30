using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/health")]
public class HealthController : ControllerBase
{
    private readonly IHealthService _healthService;

    public HealthController(IHealthService healthService)
    {
        _healthService = healthService;
    }

    // Kiểm tra API và kết nối database
    [HttpGet]
    [ProducesResponseType(typeof(HealthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HealthResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await _healthService.CheckAsync(cancellationToken);
        return result.DatabaseConnected ? Ok(result) : StatusCode(StatusCodes.Status503ServiceUnavailable, result);
    }
}
