using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/signing-keys")]
[Authorize]
public class SigningKeysController : ControllerBase
{
    private readonly ISigningKeyService _signingKeyService;

    public SigningKeysController(ISigningKeyService signingKeyService)
    {
        _signingKeyService = signingKeyService;
    }

    [HttpGet("current")]
    [ProducesResponseType(typeof(SigningKeyResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetCurrent(CancellationToken cancellationToken)
    {
        var key = await _signingKeyService.GetCurrentKeyAsync(cancellationToken);
        if (key == null)
        {
            return NoContent();
        }

        return Ok(key);
    }

    [HttpPost]
    [ProducesResponseType(typeof(SigningKeyResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RegisterKey(
        [FromBody] CreateSigningKeyRequestDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            var createdKey = await _signingKeyService.RegisterKeyAsync(request, cancellationToken);
            return CreatedAtAction(nameof(GetCurrent), new { }, createdKey);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}