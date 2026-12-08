using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api")]
public class DigitalAssetsController : ControllerBase
{
    private readonly IDigitalAssetService _assetService;

    public DigitalAssetsController(IDigitalAssetService assetService)
    {
        _assetService = assetService;
    }

    [HttpGet("vaults/{vaultId:int}/assets")]
    [ProducesResponseType(typeof(IReadOnlyList<DigitalAssetSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByVault(int vaultId, [FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _assetService.GetByVaultIdAsync(vaultId, status, cancellationToken);
        return Ok(result);
    }

    [HttpPost("vaults/{vaultId:int}/assets")]
    [ProducesResponseType(typeof(DigitalAssetSummaryDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(int vaultId, [FromBody] CreateDigitalAssetRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await _assetService.CreateAsync(vaultId, dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { assetId = created.AssetId }, created);
    }

    [HttpGet("assets/{assetId:int}")]
    [ProducesResponseType(typeof(DigitalAssetDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(int assetId, CancellationToken cancellationToken)
    {
        var result = await _assetService.GetByIdAsync(assetId, cancellationToken);
        return Ok(result);
    }

    [HttpPut("assets/{assetId:int}")]
    [ProducesResponseType(typeof(DigitalAssetSummaryDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int assetId, [FromBody] UpdateDigitalAssetRequestDto dto, CancellationToken cancellationToken)
    {
        var updated = await _assetService.UpdateAsync(assetId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("assets/{assetId:int}/revoke")]
    [ProducesResponseType(typeof(DigitalAssetSummaryDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Revoke(int assetId, CancellationToken cancellationToken)
    {
        var revoked = await _assetService.RevokeAsync(assetId, cancellationToken);
        return Ok(revoked);
    }
}
