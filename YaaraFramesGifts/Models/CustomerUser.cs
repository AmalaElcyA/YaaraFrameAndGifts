using Microsoft.AspNetCore.Identity;

namespace YaaraFramesGifts.Models;

public sealed class CustomerUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string? ProfilePictureUrl { get; set; }
    public string RegistrationMethod { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
