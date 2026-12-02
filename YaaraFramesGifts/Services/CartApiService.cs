using System.Data;
using Microsoft.EntityFrameworkCore;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class CartApiService(YaaraDbContext dbContext) : ICartApiService
{
    private const decimal FreeShippingThreshold = 999m;
    private const decimal ShippingFee = 99m;
    private const int MaximumQuantity = 99;

    public async Task<CartDto> CreateAsync(string? userId, CancellationToken cancellationToken)
    {
        var cartId = await GetOrCreateCartIdAsync(null, userId, cancellationToken);
        return await GetByIdAsync(cartId, userId, cancellationToken)
            ?? throw new InvalidOperationException("The cart could not be loaded after creation.");
    }

    public async Task<Guid> GetOrCreateCartIdAsync(
        Guid? requestedCartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            if (requestedCartId is { } guestCartId
                && guestCartId != Guid.Empty
                && await dbContext.Carts.AnyAsync(
                    cart => cart.Id == guestCartId && cart.UserId == null,
                    cancellationToken))
            {
                return guestCartId;
            }

            var anonymousCart = new Cart();
            dbContext.Carts.Add(anonymousCart);
            await dbContext.SaveChangesAsync(cancellationToken);
            return anonymousCart.Id;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var userCart = await dbContext.Carts
            .FromSqlInterpolated(
                $"SELECT * FROM [Carts] WITH (UPDLOCK, HOLDLOCK) WHERE [UserId] = {userId}")
            .SingleOrDefaultAsync(cancellationToken);

        Cart? guestCart = null;
        if (requestedCartId is { } requestedId
            && requestedId != Guid.Empty
            && requestedId != userCart?.Id)
        {
            guestCart = await dbContext.Carts
                .FromSqlInterpolated(
                    $"SELECT * FROM [Carts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {requestedId} AND [UserId] IS NULL")
                .SingleOrDefaultAsync(cancellationToken);
        }

        if (userCart is null && guestCart is not null)
        {
            guestCart.UserId = userId;
            guestCart.UpdatedAtUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return guestCart.Id;
        }

        if (userCart is null)
        {
            userCart = new Cart { UserId = userId };
            dbContext.Carts.Add(userCart);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return userCart.Id;
        }

        if (guestCart is not null)
        {
            await MergeGuestCartAsync(userCart, guestCart, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return userCart.Id;
    }

    public async Task<CartDto?> GetByIdAsync(
        Guid cartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        var cart = await GetCartQuery()
            .SingleOrDefaultAsync(
                item => item.Id == cartId
                    && (string.IsNullOrWhiteSpace(userId)
                        ? item.UserId == null
                        : item.UserId == userId),
                cancellationToken);

        return cart is null ? null : Map(cart);
    }

    public async Task<CartApiResult> AddItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        int quantity,
        CancellationToken cancellationToken)
    {
        if (!IsValidQuantity(quantity))
        {
            return new CartApiResult(CartApiStatus.InvalidQuantity, null);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        var cart = await GetLockedCartAsync(cartId, userId, cancellationToken);
        if (cart is null)
        {
            return new CartApiResult(CartApiStatus.CartNotFound, null);
        }

        var productExists = await dbContext.Products
            .AnyAsync(product => product.Id == productId, cancellationToken);
        if (!productExists)
        {
            return new CartApiResult(CartApiStatus.ProductNotFound, null);
        }

        var existingItem = await dbContext.CartItems
            .SingleOrDefaultAsync(
                item => item.CartId == cartId && item.ProductId == productId,
                cancellationToken);

        if (existingItem is not null)
        {
            if (!IsValidQuantity(existingItem.Quantity + quantity))
            {
                return new CartApiResult(CartApiStatus.InvalidQuantity, null);
            }

            existingItem.Quantity += quantity;
        }
        else
        {
            dbContext.CartItems.Add(new CartItem
            {
                CartId = cartId,
                ProductId = productId,
                Quantity = quantity
            });
        }

        cart.UpdatedAtUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetUpdatedCartAsync(cartId, userId, cancellationToken);
    }

    public async Task<CartApiResult> UpdateItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        int quantity,
        CancellationToken cancellationToken)
    {
        if (!IsValidQuantity(quantity))
        {
            return new CartApiResult(CartApiStatus.InvalidQuantity, null);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        var cart = await GetLockedCartAsync(cartId, userId, cancellationToken);
        if (cart is null)
        {
            return new CartApiResult(CartApiStatus.CartNotFound, null);
        }

        var cartItem = await dbContext.CartItems
            .SingleOrDefaultAsync(
                item => item.CartId == cartId && item.ProductId == productId,
                cancellationToken);
        if (cartItem is null)
        {
            return new CartApiResult(CartApiStatus.CartItemNotFound, null);
        }

        cartItem.Quantity = quantity;
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetUpdatedCartAsync(cartId, userId, cancellationToken);
    }

    public async Task<CartApiResult> RemoveItemAsync(
        Guid cartId,
        string? userId,
        int productId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        var cart = await GetLockedCartAsync(cartId, userId, cancellationToken);
        if (cart is null)
        {
            return new CartApiResult(CartApiStatus.CartNotFound, null);
        }

        var cartItem = await dbContext.CartItems
            .SingleOrDefaultAsync(
                item => item.CartId == cartId && item.ProductId == productId,
                cancellationToken);
        if (cartItem is null)
        {
            return new CartApiResult(CartApiStatus.CartItemNotFound, null);
        }

        dbContext.CartItems.Remove(cartItem);
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetUpdatedCartAsync(cartId, userId, cancellationToken);
    }

    public async Task<CartApiStatus> ClearAsync(
        Guid cartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        var cart = await GetLockedCartAsync(cartId, userId, cancellationToken);
        if (cart is null)
        {
            return CartApiStatus.CartNotFound;
        }

        await dbContext.CartItems
            .Where(item => item.CartId == cartId)
            .ExecuteDeleteAsync(cancellationToken);
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return CartApiStatus.Success;
    }

    private async Task MergeGuestCartAsync(
        Cart userCart,
        Cart guestCart,
        CancellationToken cancellationToken)
    {
        var guestItems = await dbContext.CartItems
            .Where(item => item.CartId == guestCart.Id)
            .ToListAsync(cancellationToken);
        var userItems = await dbContext.CartItems
            .Where(item => item.CartId == userCart.Id)
            .ToDictionaryAsync(item => item.ProductId, cancellationToken);

        foreach (var guestItem in guestItems)
        {
            if (userItems.TryGetValue(guestItem.ProductId, out var existingItem))
            {
                if (!IsValidQuantity(existingItem.Quantity + guestItem.Quantity))
                {
                    throw new CartMergeQuantityException();
                }

                existingItem.Quantity += guestItem.Quantity;
                dbContext.CartItems.Remove(guestItem);
            }
            else
            {
                guestItem.CartId = userCart.Id;
            }
        }

        dbContext.Carts.Remove(guestCart);
        userCart.UpdatedAtUtc = DateTime.UtcNow;
    }

    private IQueryable<Cart> GetCartQuery() => dbContext.Carts
        .AsNoTracking()
        .Include(cart => cart.Items)
        .ThenInclude(item => item.Product)
        .ThenInclude(product => product.Category);

    private Task<Cart?> GetLockedCartAsync(
        Guid cartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Carts
            .FromSqlInterpolated(
                $"SELECT * FROM [Carts] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {cartId}");
        query = string.IsNullOrWhiteSpace(userId)
            ? query.Where(cart => cart.UserId == null)
            : query.Where(cart => cart.UserId == userId);
        return query.SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<CartApiResult> GetUpdatedCartAsync(
        Guid cartId,
        string? userId,
        CancellationToken cancellationToken)
    {
        var cart = await GetByIdAsync(cartId, userId, cancellationToken);
        if (cart is null)
        {
            throw new InvalidOperationException("The cart disappeared after the update completed.");
        }

        return new CartApiResult(CartApiStatus.Success, cart);
    }

    private static bool IsValidQuantity(int quantity) => quantity is >= 1 and <= MaximumQuantity;

    private static CartDto Map(Cart cart)
    {
        var items = cart.Items
            .OrderBy(item => item.Id)
            .Select(item => new CartItemDto(
                item.Id,
                item.ProductId,
                item.Product.Name,
                item.Product.Category.Name,
                item.Product.Description,
                item.Product.ImageUrl,
                item.Product.Price,
                item.Quantity,
                item.Product.Price * item.Quantity))
            .ToArray();

        var itemCount = items.Sum(item => item.Quantity);
        var subtotal = items.Sum(item => item.LineTotal);
        var isFreeShippingEligible = subtotal >= FreeShippingThreshold;
        var shippingFee = isFreeShippingEligible ? 0m : ShippingFee;

        return new CartDto(
            cart.Id,
            new DateTimeOffset(DateTime.SpecifyKind(cart.CreatedAtUtc, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(cart.UpdatedAtUtc, DateTimeKind.Utc)),
            items,
            itemCount,
            subtotal,
            shippingFee,
            subtotal + shippingFee,
            isFreeShippingEligible);
    }
}

public sealed class CartMergeQuantityException()
    : InvalidOperationException(
        "The guest and account carts contain more than 99 of the same product. Reduce one cart before merging.");
