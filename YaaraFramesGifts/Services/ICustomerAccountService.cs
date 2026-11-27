using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public interface ICustomerAccountService
{
    Task<CustomerUser> FindOrCreatePhoneUserAsync(
        string phoneNumber,
        CancellationToken cancellationToken);
}
