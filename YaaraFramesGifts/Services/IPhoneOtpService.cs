namespace YaaraFramesGifts.Services;

public enum OtpRequestStatus
{
    Sent,
    Cooldown,
    LimitExceeded
}

public sealed record OtpRequestResult(
    OtpRequestStatus Status,
    int RetryAfterSeconds = 0,
    Guid ChallengeId = default);

public sealed record OtpVerificationResult(bool IsValid, string? PhoneNumber = null);

public interface IPhoneOtpService
{
    Task<OtpRequestResult> SendAsync(
        string phoneNumber,
        string purpose,
        string? userId,
        CancellationToken cancellationToken);

    Task<OtpRequestResult> ResendAsync(
        Guid challengeId,
        string purpose,
        string? userId,
        CancellationToken cancellationToken);

    Task<OtpVerificationResult> VerifyAsync(
        Guid challengeId,
        string code,
        string purpose,
        string? userId,
        CancellationToken cancellationToken);
}
