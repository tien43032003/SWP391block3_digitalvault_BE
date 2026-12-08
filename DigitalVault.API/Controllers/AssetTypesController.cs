using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/asset-types")]
public class AssetTypesController : ControllerBase
{
    private readonly IAssetTypeService _assetTypeService;

    public AssetTypesController(IAssetTypeService assetTypeService)
    {
        _assetTypeService = assetTypeService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AssetTypeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] bool? isActive, CancellationToken cancellationToken)
    {
        var result = await _assetTypeService.GetAllAsync(isActive, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{assetTypeId:int}")]
    [ProducesResponseType(typeof(AssetTypeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(int assetTypeId, CancellationToken cancellationToken)
    {
        var result = await _assetTypeService.GetByIdAsync(assetTypeId, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(AssetTypeDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateAssetTypeRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await _assetTypeService.CreateAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { assetTypeId = created.AssetTypeId }, created);
    }

    [HttpPut("{assetTypeId:int}")]
    [ProducesResponseType(typeof(AssetTypeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int assetTypeId, [FromBody] UpdateAssetTypeRequestDto dto, CancellationToken cancellationToken)
    {
        var updated = await _assetTypeService.UpdateAsync(assetTypeId, dto, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("{assetTypeId:int}/status")]
    [ProducesResponseType(typeof(AssetTypeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetStatus(int assetTypeId, [FromBody] SetAssetTypeStatusRequestDto dto, CancellationToken cancellationToken)
    {
        var updated = await _assetTypeService.SetActiveAsync(assetTypeId, dto.IsActive, cancellationToken);
        return Ok(updated);
    }
}
