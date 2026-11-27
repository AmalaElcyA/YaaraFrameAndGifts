using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using YaaraFramesGifts.Models;
using YaaraFramesGifts.Services;

namespace YaaraFramesGifts.Controllers;

/// <summary>Handles customer sign-in, external authentication, and OTP requests.</summary>
[Route("auth")]
public sealed class CustomerAuthController(
    IPhoneOtpService otpService,
    ICustomerAccountService accountService,
    UserManager<CustomerUser> userManager,
    SignInManager<CustomerUser> signInManager,
    IAuthenticationSchemeProvider authenticationSchemes,
    ILogger<CustomerAuthController> logger) : Controller
{
    private const string LoginOtpPurpose = "CustomerLogin";
    private const string PhoneChangeOtpPurpose = "PhoneChange";

    /// <summary>Starts a Google or Facebook sign-in or authenticated account-link flow.</summary>
    [HttpGet("external/{provider}")]
    [AllowAnonymous]
    public async Task<IActionResult> External(
        string provider,
        string? returnUrl,
        bool link = false)
    {
        var scheme = ResolveProvider(provider);
        if (scheme is null || await authenticationSchemes.GetSchemeAsync(scheme) is null)
        {
            return Redirect("/sign-in?error=provider-disabled");
        }

        string? linkedUserId = null;
        if (link)
        {
            linkedUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(linkedUserId))
            {
                return Redirect("/sign-in?error=sign-in-to-link");
            }
        }

        var callbackUrl = Url.Action(
            nameof(ExternalCallback),
            values: new { returnUrl = GetLocalReturnUrl(returnUrl) });
        if (callbackUrl is null)
        {
            throw new InvalidOperationException("The external authentication callback URL could not be created.");
        }

        var properties = signInManager.ConfigureExternalAuthenticationProperties(
            scheme,
            callbackUrl,
            linkedUserId);
        return Challenge(properties, scheme);
    }

    /// <summary>Completes an external sign-in after the provider callback.</summary>
    [HttpGet("external/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> ExternalCallback(string? returnUrl)
    {
        var signedInUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var info = await signInManager.GetExternalLoginInfoAsync(signedInUserId);
        if (info is null)
        {
            return Redirect("/sign-in?error=external-failed");
        }

        if (!string.IsNullOrWhiteSpace(signedInUserId))
        {
            var linkedUser = await userManager.FindByIdAsync(signedInUserId);
            if (linkedUser is null)
            {
                return Redirect("/sign-in?error=external-failed");
            }

            var existingLogins = await userManager.GetLoginsAsync(linkedUser);
            if (existingLogins.Any(login =>
                login.LoginProvider == info.LoginProvider && login.ProviderKey == info.ProviderKey))
            {
                await signInManager.RefreshSignInAsync(linkedUser);
                return LocalRedirect(GetLocalReturnUrl(returnUrl, "/profile"));
            }

            var linkResult = await userManager.AddLoginAsync(linkedUser, info);
            if (!linkResult.Succeeded)
            {
                logger.LogWarning(
                    "Could not link {Provider} authentication to customer {UserId}. Identity errors: {ErrorCodes}",
                    info.LoginProvider,
                    linkedUser.Id,
                    string.Join(", ", linkResult.Errors.Select(error => error.Code)));
                return Redirect("/profile?error=provider-link-failed");
            }

            await signInManager.RefreshSignInAsync(linkedUser);
            return LocalRedirect(GetLocalReturnUrl(returnUrl, "/profile"));
        }

        var signInResult = await signInManager.ExternalLoginSignInAsync(
            info.LoginProvider,
            info.ProviderKey,
            isPersistent: true,
            bypassTwoFactor: true);
        if (signInResult.Succeeded)
        {
            return LocalRedirect(GetLocalReturnUrl(returnUrl));
        }

        if (signInResult.IsLockedOut || signInResult.IsNotAllowed)
        {
            return Redirect("/sign-in?error=external-failed");
        }

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (!string.IsNullOrWhiteSpace(email)
            && await userManager.FindByEmailAsync(email) is not null)
        {
            return Redirect("/sign-in?error=account-link-required");
        }

        var user = new CustomerUser
        {
            UserName = $"customer-{Guid.NewGuid():N}",
            Email = email,
            EmailConfirmed = IsEmailVerified(info.Principal),
            FullName = GetExternalName(info.Principal),
            ProfilePictureUrl = GetExternalPicture(info.Principal),
            RegistrationMethod = info.LoginProvider,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var createResult = await userManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            logger.LogWarning(
                "Could not create a customer account for {Provider}. Identity errors: {ErrorCodes}",
                info.LoginProvider,
                string.Join(", ", createResult.Errors.Select(error => error.Code)));
            return Redirect("/sign-in?error=external-failed");
        }

        var addLoginResult = await userManager.AddLoginAsync(user, info);
        if (!addLoginResult.Succeeded)
        {
            var cleanupResult = await userManager.DeleteAsync(user);
            logger.LogWarning(
                "Could not persist {Provider} login for customer {UserId}. Identity errors: {ErrorCodes}; cleanup succeeded: {CleanupSucceeded}",
                info.LoginProvider,
                user.Id,
                string.Join(", ", addLoginResult.Errors.Select(error => error.Code)),
                cleanupResult.Succeeded);
            return Redirect("/sign-in?error=external-failed");
        }

        await signInManager.SignInAsync(user, isPersistent: true);
        return LocalRedirect(GetLocalReturnUrl(returnUrl));
    }

    /// <summary>Sends a mobile verification code for customer sign-in or registration.</summary>
    [HttpPost("otp/request")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> RequestOtp(
        [FromForm] RequestPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        if (!TryFormatPhoneNumber(form.CountryCode, form.MobileNumber, out var phoneNumber))
        {
            return Redirect("/sign-in?error=invalid-phone");
        }

        OtpRequestResult result;
        try
        {
            result = await otpService.SendAsync(
                phoneNumber,
                LoginOtpPurpose,
                userId: null,
                cancellationToken);
        }
        catch (SmsDeliveryException)
        {
            return Redirect("/sign-in?error=sms-unavailable");
        }
        if (result.Status != OtpRequestStatus.Sent)
        {
            var error = result.Status == OtpRequestStatus.Cooldown ? "otp-wait" : "otp-limit";
            return Redirect($"/sign-in?challenge={result.ChallengeId}&error={error}&wait={result.RetryAfterSeconds}&returnUrl={Uri.EscapeDataString(GetLocalReturnUrl(form.ReturnUrl))}");
        }

        return Redirect($"/sign-in?challenge={result.ChallengeId}&otp=sent&returnUrl={Uri.EscapeDataString(GetLocalReturnUrl(form.ReturnUrl))}");
    }

    /// <summary>Resends an unexpired mobile verification challenge.</summary>
    [HttpPost("otp/resend")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> ResendOtp(
        [FromForm] ResendPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        OtpRequestResult result;
        try
        {
            result = await otpService.ResendAsync(
                form.ChallengeId,
                LoginOtpPurpose,
                userId: null,
                cancellationToken);
        }
        catch (SmsDeliveryException)
        {
            return Redirect($"/sign-in?challenge={form.ChallengeId}&error=sms-unavailable");
        }
        if (result.Status != OtpRequestStatus.Sent)
        {
            var error = result.Status == OtpRequestStatus.Cooldown ? "otp-wait" : "otp-limit";
            return Redirect($"/sign-in?challenge={form.ChallengeId}&error={error}&wait={result.RetryAfterSeconds}&returnUrl={Uri.EscapeDataString(GetLocalReturnUrl(form.ReturnUrl))}");
        }

        return Redirect($"/sign-in?challenge={form.ChallengeId}&otp=sent&returnUrl={Uri.EscapeDataString(GetLocalReturnUrl(form.ReturnUrl))}");
    }

    /// <summary>Verifies a mobile code and signs in or creates the customer account.</summary>
    [HttpPost("otp/verify")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("customer-otp")]
    public async Task<IActionResult> VerifyOtp(
        [FromForm] VerifyPhoneOtpForm form,
        CancellationToken cancellationToken)
    {
        if (form.ChallengeId == Guid.Empty
            || form.Code is null
            || form.Code.Length != 6
            || form.Code.Any(character => !char.IsAsciiDigit(character)))
        {
            return Redirect("/sign-in?error=invalid-code");
        }

        var verification = await otpService.VerifyAsync(
            form.ChallengeId,
            form.Code,
            LoginOtpPurpose,
            userId: null,
            cancellationToken);
        if (!verification.IsValid || verification.PhoneNumber is null)
        {
            return Redirect($"/sign-in?challenge={form.ChallengeId}&error=invalid-code&returnUrl={Uri.EscapeDataString(GetLocalReturnUrl(form.ReturnUrl))}");
        }

        var user = await accountService.FindOrCreatePhoneUserAsync(
            verification.PhoneNumber,
            cancellationToken);
        await signInManager.SignInAsync(user, isPersistent: true);
        return LocalRedirect(GetLocalReturnUrl(form.ReturnUrl));
    }

    /// <summary>Ends the customer session and redirects to the storefront home page.</summary>
    [HttpPost("logout")]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return LocalRedirect("/");
    }

    private string GetLocalReturnUrl(string? returnUrl, string fallback = "/")
        => Url.IsLocalUrl(returnUrl) ? returnUrl! : fallback;

    private static string? ResolveProvider(string provider) => provider.ToLowerInvariant() switch
    {
        "google" => "Google",
        "facebook" => "Facebook",
        _ => null
    };

    private static string GetExternalName(ClaimsPrincipal principal)
    {
        var name = principal.FindFirstValue(ClaimTypes.Name)
            ?? principal.FindFirstValue("name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Yaara customer";
        }

        name = name.Trim();
        return name.Length <= 160 ? name : name[..160];
    }

    private static string? GetExternalPicture(ClaimsPrincipal principal)
    {
        var picture = principal.FindFirstValue("picture")
            ?? principal.FindFirstValue("urn:facebook:picture");
        if (!Uri.TryCreate(picture, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var imageUrl = uri.ToString();
        return imageUrl.Length <= 500 ? imageUrl : null;
    }

    private static bool IsEmailVerified(ClaimsPrincipal principal)
    {
        var verified = principal.FindFirstValue("email_verified")
            ?? principal.FindFirstValue("urn:google:email_verified");
        return bool.TryParse(verified, out var isVerified) && isVerified;
    }

    internal static bool TryFormatPhoneNumber(string? countryCode, string? mobileNumber, out string phoneNumber)
    {
        phoneNumber = string.Empty;
        if (countryCode is null
            || mobileNumber is null
            || !System.Text.RegularExpressions.Regex.IsMatch(countryCode, @"^\+[1-9]\d{0,2}$")
            || !System.Text.RegularExpressions.Regex.IsMatch(mobileNumber, @"^\d{6,14}$"))
        {
            return false;
        }

        phoneNumber = countryCode + mobileNumber;
        return IsValidE164(phoneNumber);
    }

    internal static bool IsValidE164(string? phoneNumber)
        => phoneNumber is not null
            && System.Text.RegularExpressions.Regex.IsMatch(phoneNumber, @"^\+[1-9]\d{7,14}$");
}

/// <summary>Phone number and local return destination used to request a sign-in code.</summary>
public sealed record RequestPhoneOtpForm
{
    [Required, StringLength(4)]
    public string CountryCode { get; init; } = string.Empty;

    [Required, StringLength(14)]
    public string MobileNumber { get; init; } = string.Empty;

    [StringLength(2048)]
    public string? ReturnUrl { get; init; }
}

/// <summary>Phone number, verification code, and local return destination used to sign in.</summary>
public sealed record VerifyPhoneOtpForm
{
    [Required]
    public Guid ChallengeId { get; init; }

    [Required, StringLength(6, MinimumLength = 6)]
    public string Code { get; init; } = string.Empty;

    [StringLength(2048)]
    public string? ReturnUrl { get; init; }
}

/// <summary>One-time challenge identifier and local return destination used to resend a code.</summary>
public sealed record ResendPhoneOtpForm
{
    [Required]
    public Guid ChallengeId { get; init; }

    [StringLength(2048)]
    public string? ReturnUrl { get; init; }
}
