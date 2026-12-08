using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api")]
public class AssetCoOwnersController : ControllerBase
{
    private readonly IAssetCoOwnerService _coOwnerService;

    public AssetCoOwnersController(IAssetCoOwnerService coOwnerService)
    {
        _coOwnerService = coOwnerService;
    }

    [HttpGet("assets/{assetId:int}/co-owners")]
    [ProducesResponseType(typeof(IReadOnlyList<AssetCoOwnerDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByAsset(int assetId, [FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _coOwnerService.GetByAssetIdAsync(assetId, status, cancellationToken);
        return Ok(result);
    }

    [HttpPost("assets/{assetId:int}/co-owners")]
    [ProducesResponseType(typeof(AssetCoOwnerDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Add(int assetId, [FromBody] CreateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await _coOwnerService.AddAsync(assetId, dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("co-owners/{coOwnerId:int}")]
    [ProducesResponseType(typeof(AssetCoOwnerDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int coOwnerId, [FromBody] UpdateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken)
    {
        var updated = await _coOwnerService.UpdateAsync(coOwnerId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("co-owners/{coOwnerId:int}/revoke")]
    [ProducesResponseType(typeof(AssetCoOwnerDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Revoke(int coOwnerId, CancellationToken cancellationToken)
    {
        var revoked = await _coOwnerService.RevokeAsync(coOwnerId, cancellationToken);
        return Ok(revoked);
    }
}
