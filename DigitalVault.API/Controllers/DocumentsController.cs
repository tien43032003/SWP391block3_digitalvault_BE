using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/documents")]
[Authorize]
public class DocumentsController : ControllerBase
{
    private readonly IDocumentService _documentService;

    public DocumentsController(IDocumentService documentService)
    {
        _documentService = documentService;
    }

    [HttpPost("upload")]
    [ProducesResponseType(typeof(DocumentUploadResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UploadDocument(
        [FromBody] UploadDocumentRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            // Lấy userId từ token
            var userId = AuthHelper.GetUserId(HttpContext);
            
            var result = await _documentService.UploadDocumentAsync(
                userId,
                request.Content,
                request.Signature,
                cancellationToken);

            if (!result.Success)
            {
                return BadRequest(new { message = result.ErrorMessage });
            }

            return Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized(new { message = "Yêu cầu đăng nhập" });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = $"Lỗi khi tải lên tài liệu: {ex.Message}" });
        }
    }

    [HttpGet("{documentId:int}/verify")]
    [ProducesResponseType(typeof(DocumentVerificationResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> VerifyDocument(
        int documentId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _documentService.VerifyDocumentAsync(documentId, cancellationToken);
            
            if (!result.IsValid && !string.IsNullOrEmpty(result.ErrorMessage))
            {
                return BadRequest(new { message = result.ErrorMessage });
            }

            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = $"Lỗi khi kiểm tra tài liệu: {ex.Message}" });
        }
    }
}

public class UploadDocumentRequest
{
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public byte[]? Signature { get; set; }
}