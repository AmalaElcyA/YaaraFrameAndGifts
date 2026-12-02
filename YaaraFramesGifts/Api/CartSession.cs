using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.JSInterop;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Services;

namespace YaaraFramesGifts.Api;

public sealed class CartSession(
    ICartApiService cartService,
    AuthenticationStateProvider authenticationStateProvider,
    IJSRuntime jsRuntime,
    ILogger<CartSession> logger) : IAsyncDisposable
{
    private const string CartStorageKey = "yaara-frames-gifts-cart-id";
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private IJSObjectReference? jsModule;
    private Guid? cartId;
    private bool isInitialized;

    public event Action? Changed;

    public CartDto? Cart { get; private set; }
    public int ItemCount => Cart?.ItemCount ?? 0;
    public bool IsInitialized => isInitialized;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            if (isInitialized)
            {
                return;
            }

            var storedCartId = await ReadStoredCartIdAsync();
            var userId = await GetCurrentUserIdAsync();
            cartId = await ResolveCartIdAsync(storedCartId, userId, cancellationToken);
            await LoadCartAsync(userId, cancellationToken);
            isInitialized = true;
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task AddItemAsync(
        int productId,
        int quantity = 1,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var userId = await GetCurrentUserIdAsync();
            await ResolveCurrentCartAsync(userId, cancellationToken);
            var result = await cartService.AddItemAsync(
                RequireCartId(),
                userId,
                productId,
                quantity,
                cancellationToken);
            await ApplyCartResultAsync(result);
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task UpdateQuantityAsync(
        int productId,
        int quantity,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var userId = await GetCurrentUserIdAsync();
            await ResolveCurrentCartAsync(userId, cancellationToken);
            var result = await cartService.UpdateItemAsync(
                RequireCartId(),
                userId,
                productId,
                quantity,
                cancellationToken);
            await ApplyCartResultAsync(result);
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task RemoveItemAsync(int productId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var userId = await GetCurrentUserIdAsync();
            await ResolveCurrentCartAsync(userId, cancellationToken);
            var result = await cartService.RemoveItemAsync(
                RequireCartId(),
                userId,
                productId,
                cancellationToken);
            await ApplyCartResultAsync(result);
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var userId = await GetCurrentUserIdAsync();
            await ResolveCurrentCartAsync(userId, cancellationToken);
            var status = await cartService.ClearAsync(
                RequireCartId(),
                userId,
                cancellationToken);
            EnsureSuccess(status);
            await LoadCartAsync(userId, cancellationToken);
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var userId = await GetCurrentUserIdAsync();
            await ResolveCurrentCartAsync(userId, cancellationToken);
            await LoadCartAsync(userId, cancellationToken);
            Changed?.Invoke();
        }
        finally
        {
            operationGate.Release();
        }
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (!isInitialized)
        {
            await InitializeAsync(cancellationToken);
        }
    }

    private async Task<string?> GetCurrentUserIdAsync()
    {
        var state = await authenticationStateProvider.GetAuthenticationStateAsync();
        return state.User.Identity?.IsAuthenticated == true
            ? state.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("The authenticated customer ID claim is missing.")
            : null;
    }

    private async Task ResolveCurrentCartAsync(string? userId, CancellationToken cancellationToken)
    {
        cartId = await ResolveCartIdAsync(cartId, userId, cancellationToken);
    }

    private async Task<Guid> ResolveCartIdAsync(
        Guid? requestedCartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        try
        {
            var resolvedId = await cartService.GetOrCreateCartIdAsync(
                requestedCartId,
                userId,
                cancellationToken);
            await PersistCartIdAsync(resolvedId);
            return resolvedId;
        }
        catch (CartMergeQuantityException exception)
        {
            throw new YaaraApiException(StatusCodes.Status409Conflict, exception.Message);
        }
    }

    private async Task LoadCartAsync(string? userId, CancellationToken cancellationToken)
    {
        var cart = await cartService.GetByIdAsync(RequireCartId(), userId, cancellationToken);
        if (cart is null)
        {
            throw new YaaraApiException(StatusCodes.Status404NotFound, "Your gift basket could not be found.");
        }

        await ApplyCartAsync(cart);
    }

    private async Task ApplyCartResultAsync(CartApiResult result)
    {
        EnsureSuccess(result.Status);
        if (result.Cart is null)
        {
            throw new InvalidOperationException("The cart operation did not return cart details.");
        }

        await ApplyCartAsync(result.Cart);
    }

    private async Task ApplyCartAsync(CartDto cart)
    {
        Cart = cart;
        cartId = cart.Id;
        await PersistCartIdAsync(cart.Id);
    }

    private static void EnsureSuccess(CartApiStatus status)
    {
        if (status == CartApiStatus.Success)
        {
            return;
        }

        var (statusCode, message) = status switch
        {
            CartApiStatus.CartNotFound => (StatusCodes.Status404NotFound, "Your gift basket could not be found."),
            CartApiStatus.ProductNotFound => (StatusCodes.Status404NotFound, "That gift could not be found."),
            CartApiStatus.CartItemNotFound => (StatusCodes.Status404NotFound, "That gift is not in your basket."),
            CartApiStatus.InvalidQuantity => (StatusCodes.Status400BadRequest,
                "Quantity must be between 1 and 99, and the total quantity for a product cannot exceed 99."),
            _ => (StatusCodes.Status500InternalServerError, "The basket could not be updated.")
        };
        throw new YaaraApiException(statusCode, message);
    }

    private Guid RequireCartId() => cartId is { } id && id != Guid.Empty
        ? id
        : throw new InvalidOperationException("The cart has not been initialized.");

    private async Task<Guid?> ReadStoredCartIdAsync()
    {
        try
        {
            jsModule ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/cart-session.js");
            var storedValue = await jsModule.InvokeAsync<string?>("getCartId", CartStorageKey);
            return Guid.TryParse(storedValue, out var storedId) && storedId != Guid.Empty
                ? storedId
                : null;
        }
        catch (JSException exception)
        {
            logger.LogWarning(exception, "Could not read the cart ID from browser storage.");
            return null;
        }
    }

    private async Task PersistCartIdAsync(Guid newCartId)
    {
        cartId = newCartId;
        try
        {
            jsModule ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/cart-session.js");
            await jsModule.InvokeVoidAsync("setCartId", CartStorageKey, newCartId.ToString("D"));
        }
        catch (JSException exception)
        {
            logger.LogWarning(exception, "Could not save the cart ID to browser storage.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (jsModule is not null)
        {
            try
            {
                await jsModule.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }

        operationGate.Dispose();
    }
}
