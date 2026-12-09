using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController, Authorize, Route("api/asset-types")]
public sealed class AssetTypesController(VaultService service) : VaultController
{
    [HttpGet]
    public Task<IReadOnlyList<AssetTypeOptionDto>> GetActiveAssetTypes(CancellationToken ct)
        => service.ActiveAssetTypes(ct);
}
