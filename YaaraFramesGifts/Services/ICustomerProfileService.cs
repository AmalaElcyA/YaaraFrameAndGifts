using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public interface ICustomerProfileService
{
    Task<CustomerProfileResponse?> GetAsync(string userId, CancellationToken cancellationToken);
    Task<bool> IsPhoneAvailableAsync(
        string userId,
        string phoneNumber,
        CancellationToken cancellationToken);

    Task<IdentityResult> UpdateAsync(
        string userId,
        string fullName,
        IFormFile? profilePicture,
        CancellationToken cancellationToken);

    Task<IdentityResult> UpdatePhoneAsync(
        string userId,
        string phoneNumber,
        CancellationToken cancellationToken);
}
