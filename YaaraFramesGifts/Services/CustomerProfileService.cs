using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class CustomerProfileService(
    YaaraDbContext dbContext,
    UserManager<CustomerUser> userManager,
    IWebHostEnvironment environment,
    ILogger<CustomerProfileService> logger) : ICustomerProfileService
{
    private const long MaxProfilePictureBytes = 2 * 1024 * 1024;
    private const string ProfilePictureDirectory = "uploads/profiles";

    public async Task<CustomerProfileResponse?> GetAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(
            customer => customer.Id == userId,
            cancellationToken);
        return user is null
            ? null
            : new CustomerProfileResponse(
                user.FullName,
                user.Email,
                user.PhoneNumber,
                user.RegistrationMethod,
                user.ProfilePictureUrl,
                user.CreatedAtUtc);
    }

    public Task<bool> IsPhoneAvailableAsync(
        string userId,
        string phoneNumber,
        CancellationToken cancellationToken)
        => dbContext.Users.AllAsync(
            candidate => candidate.Id == userId || candidate.PhoneNumber != phoneNumber,
            cancellationToken);

    public async Task<IdentityResult> UpdateAsync(
        string userId,
        string fullName,
        IFormFile? profilePicture,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "UserNotFound",
                Description = "The customer account could not be found."
            });
        }

        string? savedPicturePath = null;
        if (profilePicture is { Length: > 0 })
        {
            savedPicturePath = await SaveProfilePictureAsync(profilePicture, cancellationToken);
        }

        user.FullName = fullName.Trim();
        if (savedPicturePath is not null)
        {
            user.ProfilePictureUrl = savedPicturePath;
        }

        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded && savedPicturePath is not null)
        {
            DeleteProfilePicture(savedPicturePath);
        }

        return result;
    }

    public async Task<IdentityResult> UpdatePhoneAsync(
        string userId,
        string phoneNumber,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "UserNotFound",
                Description = "The customer account could not be found."
            });
        }

        var alreadyRegistered = await dbContext.Users.AnyAsync(
            candidate => candidate.Id != userId && candidate.PhoneNumber == phoneNumber,
            cancellationToken);
        if (alreadyRegistered)
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "DuplicatePhoneNumber",
                Description = "That mobile number is already connected to another account."
            });
        }

        user.PhoneNumber = phoneNumber;
        user.PhoneNumberConfirmed = true;
        return await userManager.UpdateAsync(user);
    }

    private async Task<string> SaveProfilePictureAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file.Length > MaxProfilePictureBytes)
        {
            throw new InvalidDataException("Profile pictures must be 2 MB or smaller.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp"))
        {
            throw new InvalidDataException("Use a JPG, PNG, or WEBP profile picture.");
        }

        await using var input = file.OpenReadStream();
        var signature = new byte[12];
        var bytesRead = await input.ReadAsync(signature, cancellationToken);
        if (!IsValidImageSignature(signature, bytesRead, extension))
        {
            throw new InvalidDataException("The uploaded profile picture is not a valid image.");
        }

        input.Position = 0;
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var webRoot = environment.WebRootPath
            ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var directory = Path.Combine(webRoot, "uploads", "profiles");
        Directory.CreateDirectory(directory);
        var filePath = Path.Combine(directory, fileName);
        await using (var output = new FileStream(
            filePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true))
        {
            await input.CopyToAsync(output, cancellationToken);
        }

        return $"/{ProfilePictureDirectory}/{fileName}";
    }

    private static bool IsValidImageSignature(byte[] bytes, int length, string extension)
    {
        return extension switch
        {
            ".jpg" or ".jpeg" => length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".png" => length >= 8
                && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            ".webp" => length >= 12
                && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF"
                && Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
            _ => false
        };
    }

    private void DeleteProfilePicture(string pictureUrl)
    {
        var prefix = $"/{ProfilePictureDirectory}/";
        if (!pictureUrl.StartsWith(prefix, StringComparison.Ordinal))
        {
            return;
        }

        var fileName = pictureUrl[prefix.Length..];
        if (Path.GetFileName(fileName) != fileName)
        {
            return;
        }

        var webRoot = environment.WebRootPath
            ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var filePath = Path.Combine(webRoot, "uploads", "profiles", fileName);
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch (IOException exception)
        {
            logger.LogWarning(exception, "Could not clean up an unused customer profile image.");
        }
    }
}
