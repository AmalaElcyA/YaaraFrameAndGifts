using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class PhoneOtpService(
    YaaraDbContext dbContext,
    IPasswordHasher<PhoneOtpChallenge> passwordHasher,
    ITwilioSmsSender smsSender,
    ILogger<PhoneOtpService> logger) : IPhoneOtpService
{
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SendWindow = TimeSpan.FromHours(1);
    private const int MaxSendsPerWindow = 5;
    private const int MaxVerificationAttempts = 5;

    public async Task<OtpRequestResult> SendAsync(
        string phoneNumber,
        string purpose,
        string? userId,
        CancellationToken cancellationToken)
    {
        if (!smsSender.IsConfigured)
        {
            logger.LogError("OTP delivery was requested, but the Twilio SMS provider is not configured.");
            throw new SmsDeliveryException("SMS delivery is not configured.");
        }

        var now = DateTimeOffset.UtcNow;
        await dbContext.PhoneOtpChallenges
            .Where(item => item.ExpiresAtUtc < now.Subtract(SendWindow))
            .ExecuteDeleteAsync(cancellationToken);
        var challenge = await dbContext.PhoneOtpChallenges.SingleOrDefaultAsync(
            item => item.PhoneNumber == phoneNumber && item.Purpose == purpose,
            cancellationToken);

        if (challenge is not null)
        {
            if (challenge.UserId != userId)
            {
                return new OtpRequestResult(OtpRequestStatus.LimitExceeded);
            }

            if (now - challenge.LastSentAtUtc < ResendCooldown)
            {
                return new OtpRequestResult(
                    OtpRequestStatus.Cooldown,
                    (int)Math.Ceiling((ResendCooldown - (now - challenge.LastSentAtUtc)).TotalSeconds),
                    challenge.Id);
            }

            if (now - challenge.WindowStartedAtUtc >= SendWindow)
            {
                challenge.WindowStartedAtUtc = now;
                challenge.SendCount = 0;
            }
            else if (challenge.SendCount >= MaxSendsPerWindow)
            {
                return new OtpRequestResult(
                    OtpRequestStatus.LimitExceeded,
                    (int)Math.Ceiling((SendWindow - (now - challenge.WindowStartedAtUtc)).TotalSeconds),
                    challenge.Id);
            }
        }
        else
        {
            challenge = new PhoneOtpChallenge
            {
                PhoneNumber = phoneNumber,
                Purpose = purpose,
                UserId = userId,
                WindowStartedAtUtc = now
            };
            dbContext.PhoneOtpChallenges.Add(challenge);
        }

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        challenge.CodeHash = passwordHasher.HashPassword(challenge, code);
        challenge.ExpiresAtUtc = now.Add(OtpLifetime);
        challenge.LastSentAtUtc = now;
        challenge.SendCount++;
        challenge.FailedAttempts = 0;

        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await smsSender.SendAsync(
                phoneNumber,
                $"Your Yaara Frames & Gifts verification code is {code}. It expires in 5 minutes.",
                cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The OTP provider could not be reached.");
            throw new SmsDeliveryException("The verification message could not be sent. Please try again later.");
        }

        return new OtpRequestResult(OtpRequestStatus.Sent, ChallengeId: challenge.Id);
    }

    public async Task<OtpRequestResult> ResendAsync(
        Guid challengeId,
        string purpose,
        string? userId,
        CancellationToken cancellationToken)
    {
        var challenge = await dbContext.PhoneOtpChallenges.SingleOrDefaultAsync(
            item => item.Id == challengeId && item.Purpose == purpose,
            cancellationToken);
        return challenge is null || challenge.UserId != userId
            ? new OtpRequestResult(OtpRequestStatus.LimitExceeded)
            : await SendAsync(challenge.PhoneNumber, purpose, userId, cancellationToken);
    }

    public async Task<OtpVerificationResult> VerifyAsync(
        Guid challengeId,
        string code,
        string purpose,
        string? userId,
        CancellationToken cancellationToken)
    {
        var challenge = await dbContext.PhoneOtpChallenges.SingleOrDefaultAsync(
            item => item.Id == challengeId && item.Purpose == purpose,
            cancellationToken);
        if (challenge is null
            || challenge.UserId != userId
            || challenge.FailedAttempts >= MaxVerificationAttempts
            || challenge.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || string.IsNullOrWhiteSpace(challenge.CodeHash))
        {
            return new OtpVerificationResult(false);
        }

        var verification = passwordHasher.VerifyHashedPassword(challenge, challenge.CodeHash, code);
        if (verification == PasswordVerificationResult.Failed)
        {
            challenge.FailedAttempts++;
            if (challenge.FailedAttempts >= MaxVerificationAttempts)
            {
                challenge.CodeHash = string.Empty;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return new OtpVerificationResult(false);
        }

        var phoneNumber = challenge.PhoneNumber;
        dbContext.PhoneOtpChallenges.Remove(challenge);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new OtpVerificationResult(true, phoneNumber);
    }
}
