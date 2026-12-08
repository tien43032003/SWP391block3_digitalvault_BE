using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/vaults")]
public class VaultsController : ControllerBase
{
    private readonly IVaultService _vaultService;

    public VaultsController(IVaultService vaultService)
    {
        _vaultService = vaultService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<VaultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _vaultService.GetMyVaultsAsync(status, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{vaultId:int}")]
    [ProducesResponseType(typeof(VaultDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(int vaultId, CancellationToken cancellationToken)
    {
        var result = await _vaultService.GetMyVaultByIdAsync(vaultId, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(VaultDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateVaultRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await _vaultService.CreateVaultAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { vaultId = created.VaultId }, created);
    }

    [HttpPut("{vaultId:int}")]
    [ProducesResponseType(typeof(VaultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int vaultId, [FromBody] UpdateVaultRequestDto dto, CancellationToken cancellationToken)
    {
        var updated = await _vaultService.UpdateVaultAsync(vaultId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("{vaultId:int}/close")]
    [ProducesResponseType(typeof(VaultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Close(int vaultId, CancellationToken cancellationToken)
    {
        var closed = await _vaultService.CloseVaultAsync(vaultId, cancellationToken);
        return Ok(closed);
    }
}
