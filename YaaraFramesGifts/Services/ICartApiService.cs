using YaaraFramesGifts.DTOs;

namespace YaaraFramesGifts.Services;

public interface ICartApiService
{
    Task<CartDto> CreateAsync(string? userId, CancellationToken cancellationToken);
    Task<Guid> GetOrCreateCartIdAsync(
        Guid? requestedCartId,
        string? userId,
        CancellationToken cancellationToken);
    Task<CartDto?> GetByIdAsync(Guid cartId, string? userId, CancellationToken cancellationToken);
    Task<CartApiResult> AddItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        int quantity,
        CancellationToken cancellationToken);
    Task<CartApiResult> UpdateItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        int quantity,
        CancellationToken cancellationToken);
    Task<CartApiResult> RemoveItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        CancellationToken cancellationToken);
    Task<CartApiStatus> ClearAsync(Guid cartId, string? userId, CancellationToken cancellationToken);
}

public enum CartApiStatus
{
    Success,
    CartNotFound,
    ProductNotFound,
    CartItemNotFound,
    InvalidQuantity
}

public sealed record CartApiResult(CartApiStatus Status, CartDto? Cart);
