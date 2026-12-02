using YaaraFramesGifts.DTOs;

namespace YaaraFramesGifts.Services;

public interface ICheckoutService
{
    Task<IReadOnlyList<CustomerAddressDto>> GetAddressesAsync(string userId, CancellationToken cancellationToken = default);
    Task<CustomerAddressDto?> GetAddressAsync(string userId, int addressId, CancellationToken cancellationToken = default);
    Task<CustomerAddressDto> SaveAddressAsync(string userId, CustomerAddressRequest request, int? addressId = null, CancellationToken cancellationToken = default);
    Task DeleteAddressAsync(string userId, int addressId, CancellationToken cancellationToken = default);
    Task SetDefaultAddressAsync(string userId, int addressId, CancellationToken cancellationToken = default);
    Task<ShippingQuoteDto> QuoteShippingAsync(
        string userId,
        Guid cartId,
        string deliveryMethod,
        string? pinCode,
        CancellationToken cancellationToken = default);
    Task<PlaceOrderResultDto> PlaceOrderAsync(string userId, PlaceOrderRequest request, CancellationToken cancellationToken = default);
    Task<OrderSummaryDto?> GetOrderAsync(string userId, Guid orderId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrderSummaryDto>> GetOrdersAsync(string userId, CancellationToken cancellationToken = default);
    Task<PlaceOrderResultDto> VerifyPaymentAsync(string userId, VerifyPaymentRequest request, CancellationToken cancellationToken = default);
    object GetShopPickup();
}
