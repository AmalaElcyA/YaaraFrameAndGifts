namespace YaaraFramesGifts.Models;

public sealed class PhoneOtpChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PhoneNumber { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? UserId { get; set; }
    public string CodeHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset LastSentAtUtc { get; set; }
    public DateTimeOffset WindowStartedAtUtc { get; set; }
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
