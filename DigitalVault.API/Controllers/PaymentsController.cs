using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalVault.API.Controllers;

/// <summary>Endpoints for creating and confirming VNPAY subscription payments.</summary>
[ApiController]
[Route("api/payments/vnpay")]
public sealed class PaymentsController : ControllerBase
{
    private readonly IVnPayService _vnPayService;

    public PaymentsController(IVnPayService vnPayService)
    {
        _vnPayService = vnPayService;
    }

    /// <summary>Creates a pending subscription payment and returns its VNPAY checkout URL.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(VnPayPaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<VnPayPaymentResponse>> CreatePayment(
        [FromBody] CreateVnPayPaymentRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _vnPayService.CreatePaymentAsync(
                request,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            return Ok(response);
        }
        catch (VnPayServiceException exception)
        {
            return Problem(
                statusCode: exception.StatusCode,
                title: exception.StatusCode == StatusCodes.Status503ServiceUnavailable
                    ? "VNPAY unavailable"
                    : "Payment request failed",
                detail: exception.Message);
        }
    }

    /// <summary>Verifies the browser return signature and reports the server-side transaction status.</summary>
    [HttpGet("return")]
    [ProducesResponseType(typeof(VnPayPaymentStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<VnPayPaymentStatusResponse>> Return(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _vnPayService.HandleReturnAsync(GetQueryParameters(), cancellationToken));
        }
        catch (VnPayCallbackException exception)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid VNPAY callback",
                detail: exception.Message);
        }
        catch (VnPayServiceException exception)
        {
            return Problem(
                statusCode: exception.StatusCode,
                title: exception.StatusCode == StatusCodes.Status503ServiceUnavailable
                    ? "VNPAY unavailable"
                    : "Payment transaction not found",
                detail: exception.Message);
        }
    }

    /// <summary>Processes the server-to-server VNPAY IPN notification idempotently.</summary>
    [HttpGet("ipn")]
    [ProducesResponseType(typeof(VnPayIpnResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<VnPayIpnResponse>> Ipn(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _vnPayService.HandleIpnAsync(GetQueryParameters(), cancellationToken));
        }
        catch (VnPayCallbackException exception)
        {
            return Ok(new VnPayIpnResponse(exception.ResponseCode, exception.Message));
        }
        catch (VnPayServiceException exception)
        {
            return Problem(
                statusCode: exception.StatusCode,
                title: "VNPAY unavailable",
                detail: exception.Message);
        }
    }

    private IReadOnlyDictionary<string, string> GetQueryParameters()
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Request.Query)
        {
            if (item.Value.Count != 1)
            {
                throw new VnPayCallbackException("97", "Invalid callback parameters.");
            }

            parameters[item.Key] = item.Value[0] ?? string.Empty;
        }

        return parameters;
    }
}
