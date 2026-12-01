using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DigitalVault.API.Controllers;

public abstract class VaultController : ControllerBase
{
    protected int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new WorkflowException(401, "Authentication required.");
    protected string SessionId => User.FindFirstValue("vault_session") ?? throw new WorkflowException(401, "Login required.");
}

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record LoginInput([Required, EmailAddress, StringLength(150)] string Email, [Required, StringLength(1024)] string Password);

[ApiController, Route("api/auth")]
public sealed class AuthController(
    IdentityService identity,
    OtpService otp,
    PasswordAuthenticationService authentication,
    IAccessTokenIssuer issuer) : VaultController
{
    [HttpPost("register"), EnableRateLimiting("login")]
    [ProducesResponseType(typeof(RegistrationDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<RegistrationDto>> Register(RegisterInput input, CancellationToken ct)
    {
        var result = await identity.Register(input, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("register/request"), EnableRateLimiting("otp")]
    [ProducesResponseType(typeof(RegisterChallengeDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<RegisterChallengeDto>> RequestRegister([FromBody] RegisterInput input, CancellationToken ct)
    {
        var result = await identity.RequestRegister(input, ct);
        return Ok(result);
    }

    [HttpPost("register/confirm"), EnableRateLimiting("otp")]
    [ProducesResponseType(typeof(RegistrationDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<RegistrationDto>> ConfirmRegister([FromBody] ConfirmRegisterInput input, CancellationToken ct)
    {
        var result = await identity.ConfirmRegister(input, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("login"), EnableRateLimiting("login")]
    [ProducesResponseType(typeof(TokenDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(LoginChallengeDto), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Login(LoginInput input, CancellationToken ct)
    {
        var result = await authentication.Login(input.Email, input.Password, ct);
        return result is LoginChallengeDto ? Accepted(result) : Ok(result);
    }

    [AllowAnonymous, HttpPost("forgot-password"), EnableRateLimiting("otp")]
    [ProducesResponseType(typeof(ForgotPasswordResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ForgotPasswordResponseDto>> ForgotPassword([FromBody] ForgotPasswordInput input, CancellationToken ct)
    {
        var result = await identity.ForgotPassword(input, ct);
        return Ok(result);
    }

    [AllowAnonymous, HttpPost("forgot-password/verify-otp"), EnableRateLimiting("otp")]
    [ProducesResponseType(typeof(VerifyForgotPasswordOtpResponseDto), StatusCodes.Status200OK)]
    public ActionResult<VerifyForgotPasswordOtpResponseDto> VerifyForgotPasswordOtp([FromBody] VerifyForgotPasswordOtpInput input)
    {
        var result = identity.VerifyForgotPasswordOtp(input);
        return Ok(result);
    }

    [AllowAnonymous, HttpPost("reset-password"), EnableRateLimiting("otp")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordInput input, CancellationToken ct)
    {
        await identity.ResetPassword(input, ct);
        return Ok(new { message = "Đặt lại mật khẩu thành công." });
    }

    [HttpPost("refresh-token"), EnableRateLimiting("login")]
    [ProducesResponseType(typeof(TokenDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TokenDto>> RefreshToken([FromBody] RefreshTokenInput input, CancellationToken ct)
    {
        var result = await identity.RefreshAccessTokenAsync(input.RefreshToken, issuer, ct);
        return Ok(result);
    }

    [HttpPost("2fa/verify"), EnableRateLimiting("otp")]
    [ProducesResponseType(typeof(TokenDto), StatusCodes.Status200OK)]
    public async Task<TokenDto> VerifyFactor(FactorInput input, CancellationToken ct) =>
        await authentication.Verify(input, ct);

    [HttpPost("2fa/resend"), EnableRateLimiting("otp")]
    public Task<LoginChallengeDto> ResendFactor(FactorResendInput input, CancellationToken ct) =>
        authentication.Resend(input, ct);

    [Authorize, HttpGet("me")]
    public Task<MeDto> Me(CancellationToken ct) =>
        identity.Me(UserId, ct);

    [Authorize, HttpPut("profile")]
    public async Task<ActionResult<MeDto>> UpdateProfile([FromBody] UpdateProfileInput input, CancellationToken ct)
    {
        var result = await identity.UpdateProfileAndGetMe(UserId, input, ct);
        return Ok(result);
    }

    [Authorize, HttpPost("change-password/request"), EnableRateLimiting("otp")]
    public async Task<ActionResult<ChangePasswordChallengeDto>> RequestChangePassword([FromBody] ChangePasswordRequestInput input, CancellationToken ct)
    {
        var result = await identity.RequestPasswordChange(UserId, input, ct);
        return Ok(result);
    }

    [Authorize, HttpPost("change-password/confirm"), EnableRateLimiting("otp")]
    public async Task<IActionResult> ConfirmChangePassword([FromBody] ConfirmChangePasswordInput input, CancellationToken ct)
    {
        await identity.ConfirmPasswordChange(UserId, input, ct);
        return Ok(new { message = "Đổi mật khẩu thành công." });
    }

    [Authorize, HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] LogoutInput? input, CancellationToken ct)
    {
        otp.Revoke(SessionId);
        if (input is not null && !string.IsNullOrWhiteSpace(input.RefreshToken))
        {
            await identity.RevokeRefreshTokenAsync(input.RefreshToken, ct);
        }
        return NoContent();
    }
}
