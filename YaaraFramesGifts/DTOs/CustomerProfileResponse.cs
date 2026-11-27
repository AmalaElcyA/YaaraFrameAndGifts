namespace YaaraFramesGifts.DTOs;

/// <summary>Customer account details visible to the signed-in customer.</summary>
public sealed record CustomerProfileResponse(
    string FullName,
    string? Email,
    string? PhoneNumber,
    string RegistrationMethod,
    string? ProfilePictureUrl,
    DateTimeOffset CreatedAtUtc);
