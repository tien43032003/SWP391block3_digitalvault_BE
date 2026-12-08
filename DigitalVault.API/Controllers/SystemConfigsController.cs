using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/system-configs")]
public class SystemConfigsController : ControllerBase
{
    private readonly ISystemConfigService _systemConfigService;

    public SystemConfigsController(ISystemConfigService systemConfigService)
    {
        _systemConfigService = systemConfigService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SystemConfigDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] string? category, CancellationToken cancellationToken)
    {
        var result = await _systemConfigService.GetAllAsync(category, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{configKey}")]
    [ProducesResponseType(typeof(SystemConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByKey(string configKey, CancellationToken cancellationToken)
    {
        var result = await _systemConfigService.GetByKeyAsync(configKey, cancellationToken);
        return Ok(result);
    }

    [HttpPut("{configKey}")]
    [ProducesResponseType(typeof(SystemConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upsert(string configKey, [FromBody] UpsertSystemConfigRequestDto dto, CancellationToken cancellationToken)
    {
        var result = await _systemConfigService.UpsertAsync(configKey, dto, cancellationToken);
        return Ok(result);
    }
}
