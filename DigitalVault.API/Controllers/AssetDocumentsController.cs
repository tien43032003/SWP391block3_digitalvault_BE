using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api")]
public class AssetDocumentsController : ControllerBase
{
    private readonly IAssetDocumentService _documentService;

    public AssetDocumentsController(IAssetDocumentService documentService)
    {
        _documentService = documentService;
    }

    [HttpGet("assets/{assetId:int}/documents")]
    [ProducesResponseType(typeof(IReadOnlyList<AssetDocumentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByAsset(int assetId, [FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _documentService.GetByAssetIdAsync(assetId, status, cancellationToken);
        return Ok(result);
    }

    [HttpPost("assets/{assetId:int}/documents")]
    [ProducesResponseType(typeof(AssetDocumentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload(int assetId, IFormFile? file, CancellationToken cancellationToken)
    {
        if (file == null || file.Length == 0)
        {
            throw new BadRequestException("Vui lòng chọn tệp tin hợp lệ để tải lên.");
        }

        await using var stream = file.OpenReadStream();
        var command = new UploadAssetDocumentCommand
        {
            AssetId = assetId,
            FileName = file.FileName,
            ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            FileSize = file.Length,
            ContentStream = stream
        };

        var created = await _documentService.UploadAsync(command, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpGet("documents/{documentId:int}/download")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Download(int documentId, CancellationToken cancellationToken)
    {
        var file = await _documentService.DownloadAsync(documentId, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPatch("documents/{documentId:int}/revoke")]
    [ProducesResponseType(typeof(AssetDocumentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Revoke(int documentId, CancellationToken cancellationToken)
    {
        var revoked = await _documentService.RevokeAsync(documentId, cancellationToken);
        return Ok(revoked);
    }
}
