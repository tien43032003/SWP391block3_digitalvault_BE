using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

// Quản lý khóa ký số của chính người dùng đang đăng nhập; mọi vai trò dùng được và không bị chặn khi hết hạn gói.
[ApiController, Authorize, Route("api/signing-keys")]
public sealed class SigningKeyController(SigningKeyService service) : VaultController
{
    [HttpGet("current")]
    [ProducesResponseType(typeof(SigningKeyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetCurrent(CancellationToken ct)
    {
        var current = await service.GetCurrentAsync(UserId, ct);
        return current is null ? NoContent() : Ok(current);
    }

    [HttpPost]
    [ProducesResponseType(typeof(SigningKeyDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<SigningKeyDto>> Register([FromBody] RegisterSigningKeyInput input, CancellationToken ct)
    {
        var created = await service.RegisterAsync(UserId, input, ct);
        return CreatedAtAction(nameof(GetCurrent), null, created);
    }
}
