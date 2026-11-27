using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class CustomerAccountService(
    YaaraDbContext dbContext,
    UserManager<CustomerUser> userManager,
    ILogger<CustomerAccountService> logger) : ICustomerAccountService
{
    public async Task<CustomerUser> FindOrCreatePhoneUserAsync(
        string phoneNumber,
        CancellationToken cancellationToken)
    {
        var existingUser = await dbContext.Users.SingleOrDefaultAsync(
            user => user.PhoneNumber == phoneNumber,
            cancellationToken);
        if (existingUser is not null)
        {
            return existingUser;
        }

        var user = new CustomerUser
        {
            UserName = $"customer-{Guid.NewGuid():N}",
            FullName = "Mobile customer",
            PhoneNumber = phoneNumber,
            PhoneNumberConfirmed = true,
            RegistrationMethod = "Mobile",
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var result = await userManager.CreateAsync(user);
        if (result.Succeeded)
        {
            return user;
        }

        existingUser = await dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.PhoneNumber == phoneNumber,
            cancellationToken);
        if (existingUser is not null)
        {
            return existingUser;
        }

        logger.LogError(
            "Could not create a customer account after mobile verification. Identity errors: {ErrorCodes}",
            string.Join(", ", result.Errors.Select(error => error.Code)));
        throw new InvalidOperationException("The verified phone number could not be registered.");
    }
}
