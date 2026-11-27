using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.RateLimiting;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Models;
using YaaraFramesGifts.Services;

namespace YaaraFramesGifts.Controllers;

/// <summary>Reads and updates the signed-in customer's account profile.</summary>
[Authorize]
[Route("auth/profile")]
public sealed class CustomerProfileController(
    ICustomerProfileService profileService,
    IPhoneOtpService otpService,
    SignInManager<CustomerUser> signInManager,
    ILogger<CustomerProfileController> logger) : Controller
{
    private const string PhoneChangeOtpPurpose = "PhoneChange";

    /// <summary>Returns the signed-in customer's profile.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(CustomerProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var profile = await profileService.GetAsync(CurrentUserId, cancellationToken);
        return profile is null ? NotFound() : Ok(profile);
    }

    /// <summary>Updates the customer's name and optional profile picture.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        [FromForm] UpdateCustomerProfileForm form,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Redirect("/profile?error=profile-invalid");
        }

        try
        {
            var result = await profileService.UpdateAsync(
                CurrentUserId,
                form.FullName,
                form.ProfilePicture,
                cancellationToken);
            if (!result.Succeeded)
            {
                logger.LogWarning(
                    "Customer profile update failed for user {UserId}. Identity errors: {ErrorCodes}",
                    CurrentUserId,
                    string.Join(", ", result.Errors.Select(error => error.Code)));
                return Redirect("/profile?error=profile-save");
            }
        }
        catch (InvalidDataException)
        {
            return Redirect("/profile?error=picture-invalid");
        }

        var user = await signInManager.UserManager.FindByIdAsync(CurrentUserId);
        if (user is not null)
        {
            await signInManager.RefreshSignInAsync(user);
        }

        return Redirect("/profile?saved=1");
    }

    /// <summary>Sends a verification code before changing the customer's phone number.</summary>
    [HttpPost("phone/request")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> RequestPhoneChange(
        [FromForm] RequestPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        if (!CustomerAuthController.TryFormatPhoneNumber(form.CountryCode, form.MobileNumber, out var phoneNumber))
        {
            return Redirect("/profile?error=invalid-phone");
        }

        if (!await profileService.IsPhoneAvailableAsync(CurrentUserId, phoneNumber, cancellationToken))
        {
            return Redirect("/profile?error=phone-in-use");
        }

        OtpRequestResult result;
        try
        {
            result = await otpService.SendAsync(
                phoneNumber,
                PhoneChangeOtpPurpose,
                CurrentUserId,
                cancellationToken);
        }
        catch (SmsDeliveryException)
        {
            return Redirect("/profile?error=sms-unavailable");
        }
        if (result.Status != OtpRequestStatus.Sent)
        {
            var error = result.Status == OtpRequestStatus.Cooldown ? "otp-wait" : "otp-limit";
            return Redirect($"/profile?challenge={result.ChallengeId}&error={error}&wait={result.RetryAfterSeconds}");
        }

        return Redirect($"/profile?challenge={result.ChallengeId}&phoneOtp=sent");
    }

    /// <summary>Resends a phone-change code while its challenge is active.</summary>
    [HttpPost("phone/resend")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> ResendPhoneChangeOtp(
        [FromForm] ResendPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        OtpRequestResult result;
        try
        {
            result = await otpService.ResendAsync(
                form.ChallengeId,
                PhoneChangeOtpPurpose,
                CurrentUserId,
                cancellationToken);
        }
        catch (SmsDeliveryException)
        {
            return Redirect($"/profile?challenge={form.ChallengeId}&error=sms-unavailable");
        }
        if (result.Status != OtpRequestStatus.Sent)
        {
            var error = result.Status == OtpRequestStatus.Cooldown ? "otp-wait" : "otp-limit";
            return Redirect($"/profile?challenge={form.ChallengeId}&error={error}&wait={result.RetryAfterSeconds}");
        }

        return Redirect($"/profile?challenge={form.ChallengeId}&phoneOtp=sent");
    }

    /// <summary>Verifies the phone-change code and saves the confirmed number.</summary>
    [HttpPost("phone/verify")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> VerifyPhoneChange(
        [FromForm] VerifyPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        if (form.ChallengeId == Guid.Empty
            || form.Code is null
            || form.Code.Length != 6
            || form.Code.Any(character => !char.IsAsciiDigit(character)))
        {
            return Redirect("/profile?error=invalid-code");
        }

        var verification = await otpService.VerifyAsync(
            form.ChallengeId,
            form.Code,
            PhoneChangeOtpPurpose,
            CurrentUserId,
            cancellationToken);
        if (!verification.IsValid || verification.PhoneNumber is null)
        {
            return Redirect($"/profile?challenge={form.ChallengeId}&error=invalid-code");
        }

        var result = await profileService.UpdatePhoneAsync(
            CurrentUserId,
            verification.PhoneNumber,
            cancellationToken);
        if (!result.Succeeded)
        {
            logger.LogWarning(
                "Customer phone update failed for user {UserId}. Identity errors: {ErrorCodes}",
                CurrentUserId,
                string.Join(", ", result.Errors.Select(error => error.Code)));
            return Redirect("/profile?error=phone-save");
        }

        var user = await signInManager.UserManager.FindByIdAsync(CurrentUserId);
        if (user is not null)
        {
            await signInManager.RefreshSignInAsync(user);
        }

        return Redirect("/profile?phoneSaved=1");
    }

    private string CurrentUserId
        => User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated customer ID claim is missing.");
}

/// <summary>Validated profile fields submitted by the signed-in customer.</summary>
public sealed record UpdateCustomerProfileForm
{
    [Required, StringLength(160, MinimumLength = 1)]
    public string FullName { get; init; } = string.Empty;

    public IFormFile? ProfilePicture { get; init; }
}
