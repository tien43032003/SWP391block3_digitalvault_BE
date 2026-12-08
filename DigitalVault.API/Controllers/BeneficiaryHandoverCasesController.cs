using DigitalVault.BLL.DTOs.Beneficiary;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

[ApiController]
[Route("api/beneficiary/handover-cases")]
public class BeneficiaryHandoverCasesController : ControllerBase
{
    private readonly IBeneficiaryHandoverService _beneficiaryHandoverService;

    public BeneficiaryHandoverCasesController(IBeneficiaryHandoverService beneficiaryHandoverService)
    {
        _beneficiaryHandoverService = beneficiaryHandoverService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<BeneficiaryCaseSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyCases(CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.GetMyCasesAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("{handoverId:int}/otp/request")]
    [ProducesResponseType(typeof(OtpRequestResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestOtp(int handoverId, CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.RequestOtpAsync(handoverId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{handoverId:int}/otp/verify")]
    [ProducesResponseType(typeof(OtpVerifyResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyOtp(
        int handoverId,
        [FromBody] OtpVerifyRequestDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.VerifyOtpAsync(handoverId, dto, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{handoverId:int}/inheritance")]
    [ProducesResponseType(typeof(BeneficiaryInheritanceDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInheritance(int handoverId, CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.GetInheritanceAsync(handoverId, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{handoverId:int}/documents/{documentId:int}/download")]
    public async Task<IActionResult> DownloadAssetDocument(int handoverId, int documentId, CancellationToken cancellationToken)
    {
        var file = await _beneficiaryHandoverService.DownloadAssetDocumentAsync(handoverId, documentId, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpGet("{handoverId:int}/documents/{documentId:int}/verify")]
    [ProducesResponseType(typeof(DocumentIntegrityResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyAssetDocumentIntegrity(int handoverId, int documentId, CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.VerifyAssetDocumentIntegrityAsync(handoverId, documentId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{handoverId:int}/confirm-receipt")]
    [ProducesResponseType(typeof(BeneficiaryReceiptDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmReceipt(
        int handoverId,
        [FromBody] ConfirmReceiptRequestDto? dto,
        CancellationToken cancellationToken)
    {
        var result = await _beneficiaryHandoverService.ConfirmReceiptAsync(
            handoverId,
            dto ?? new ConfirmReceiptRequestDto(),
            cancellationToken);
        return Ok(result);
    }
}
