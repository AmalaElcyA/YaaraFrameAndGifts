using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class CheckoutService(
    YaaraDbContext dbContext,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory) : ICheckoutService
{
    private const decimal DefaultFreeShippingThreshold = 999m;

    public async Task<IReadOnlyList<CustomerAddressDto>> GetAddressesAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        return await dbContext.CustomerAddresses.AsNoTracking()
            .Where(address => address.UserId == userId)
            .OrderByDescending(address => address.IsDefault)
            .ThenByDescending(address => address.CreatedAtUtc)
            .Select(address => MapAddress(address))
            .ToListAsync(cancellationToken);
    }

    public async Task<CustomerAddressDto?> GetAddressAsync(
        string userId, int addressId, CancellationToken cancellationToken = default)
    {
        var address = await dbContext.CustomerAddresses.AsNoTracking()
            .SingleOrDefaultAsync(item => item.AddressId == addressId && item.UserId == userId, cancellationToken);
        return address is null ? null : MapAddress(address);
    }

    public async Task<CustomerAddressDto> SaveAddressAsync(
        string userId,
        CustomerAddressRequest request,
        int? addressId = null,
        CancellationToken cancellationToken = default)
    {
        ValidateAddress(request);
        CustomerAddress address;
        if (addressId is int id)
        {
            address = await dbContext.CustomerAddresses
                .SingleAsync(item => item.AddressId == id && item.UserId == userId, cancellationToken);
        }
        else
        {
            address = new CustomerAddress { UserId = userId };
            dbContext.CustomerAddresses.Add(address);
        }

        var shouldBeDefault = request.IsDefault
            || addressId is null
                && !await dbContext.CustomerAddresses.AnyAsync(
                    item => item.UserId == userId,
                    cancellationToken);
        address.FullName = request.FullName.Trim();
        address.MobileNumber = request.MobileNumber.Trim();
        address.AlternateMobileNumber = NullIfWhiteSpace(request.AlternateMobileNumber);
        address.DoorNumber = request.DoorNumber.Trim();
        address.BuildingName = NullIfWhiteSpace(request.BuildingName);
        address.StreetName = request.StreetName.Trim();
        address.Area = request.Area.Trim();
        address.Landmark = NullIfWhiteSpace(request.Landmark);
        address.City = request.City.Trim();
        address.District = request.District.Trim();
        address.State = request.State.Trim();
        address.PinCode = request.PinCode.Trim();
        address.Country = string.IsNullOrWhiteSpace(request.Country) ? "India" : request.Country.Trim();
        address.DeliveryInstructions = NullIfWhiteSpace(request.DeliveryInstructions);
        address.IsDefault = shouldBeDefault;
        address.UpdatedAtUtc = DateTimeOffset.UtcNow;

        if (shouldBeDefault)
        {
            await dbContext.CustomerAddresses
                .Where(item => item.UserId == userId && item.AddressId != address.AddressId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsDefault, false), cancellationToken);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        return MapAddress(address);
    }

    public async Task DeleteAddressAsync(
        string userId, int addressId, CancellationToken cancellationToken = default)
    {
        var address = await dbContext.CustomerAddresses
            .SingleOrDefaultAsync(item => item.AddressId == addressId && item.UserId == userId, cancellationToken);
        if (address is not null)
        {
            var wasDefault = address.IsDefault;
            dbContext.CustomerAddresses.Remove(address);
            await dbContext.SaveChangesAsync(cancellationToken);
            if (wasDefault)
            {
                var nextDefault = await dbContext.CustomerAddresses
                    .Where(item => item.UserId == userId)
                    .OrderBy(item => item.CreatedAtUtc)
                    .ThenBy(item => item.AddressId)
                    .FirstOrDefaultAsync(cancellationToken);
                if (nextDefault is not null)
                {
                    nextDefault.IsDefault = true;
                    nextDefault.UpdatedAtUtc = DateTimeOffset.UtcNow;
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }
        }
    }

    public async Task SetDefaultAddressAsync(
        string userId, int addressId, CancellationToken cancellationToken = default)
    {
        var address = await dbContext.CustomerAddresses
            .SingleOrDefaultAsync(item => item.AddressId == addressId && item.UserId == userId, cancellationToken)
            ?? throw new InvalidOperationException("Address was not found.");
        await dbContext.CustomerAddresses
            .Where(item => item.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsDefault, false), cancellationToken);
        address.IsDefault = true;
        address.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<ShippingQuoteDto> QuoteShippingAsync(
        string userId,
        Guid cartId,
        string deliveryMethod,
        string? pinCode,
        CancellationToken cancellationToken = default)
    {
        var cart = await LoadCartAsync(cartId, userId, cancellationToken)
            ?? throw new InvalidOperationException("Cart was not found.");
        var subtotal = cart.Items.Sum(item => item.Product.Price * item.Quantity);
        if (string.Equals(deliveryMethod, "Pickup", StringComparison.OrdinalIgnoreCase))
        {
            return new ShippingQuoteDto(true, 0m, subtotal, subtotal, null,
                "Shop pickup is available with no delivery charge.");
        }

        if (string.IsNullOrWhiteSpace(pinCode) || pinCode.Length != 6 || !pinCode.All(char.IsAsciiDigit))
        {
            return new ShippingQuoteDto(false, 0m, subtotal, subtotal, null,
                "Enter a valid 6-digit PIN code.");
        }

        var rule = await FindShippingRuleAsync(pinCode, cancellationToken);
        if (rule is null)
        {
            return new ShippingQuoteDto(false, 0m, subtotal, subtotal, null,
                "Delivery is not currently configured for this PIN code.");
        }
        if (!rule.IsServiceable)
        {
            return new ShippingQuoteDto(false, 0m, subtotal, subtotal, rule.EstimatedDeliveryDays,
                "Delivery is unavailable for this PIN code.");
        }

        var threshold = rule.FreeShippingThreshold ?? ConfigurationThreshold();
        var fee = subtotal >= threshold ? 0m : rule.DeliveryCharge;
        return new ShippingQuoteDto(true, fee, subtotal + fee, subtotal, rule.EstimatedDeliveryDays,
            fee == 0m ? "Complimentary delivery is available." : "Delivery is available for this PIN code.");
    }

    public async Task<PlaceOrderResultDto> PlaceOrderAsync(
        string userId, PlaceOrderRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(request.DeliveryMethod, "Pickup", StringComparison.OrdinalIgnoreCase))
        {
            request.DeliveryMethod = "HomeDelivery";
        }
        if (request.PaymentMethod is not ("COD" or "Razorpay"))
        {
            throw new InvalidOperationException("The selected payment method is not available.");
        }
        var codEnabled = !bool.TryParse(configuration["Checkout:CodEnabled"], out var configuredCodEnabled)
            || configuredCodEnabled;
        if (request.PaymentMethod == "COD" && !codEnabled)
        {
            throw new InvalidOperationException("Cash on delivery is currently unavailable.");
        }
        if (request.SaveAddress && request.Address is null)
        {
            throw new InvalidOperationException("Address details are required to save a new address.");
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await dbContext.Orders.AsNoTracking()
                .SingleOrDefaultAsync(order => order.UserId == userId
                    && order.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return await MapPlaceResultAsync(existing, cancellationToken);
            }
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var cart = await LoadCartAsync(request.CartId, userId, cancellationToken)
            ?? throw new InvalidOperationException("Your cart could not be found.");
        if (cart.Items.Count == 0)
        {
            throw new InvalidOperationException("Your cart is empty.");
        }

        CustomerAddress? address = null;
        if (request.DeliveryMethod == "HomeDelivery")
        {
            if (request.AddressId is int addressId)
            {
                address = await dbContext.CustomerAddresses
                    .SingleOrDefaultAsync(item => item.AddressId == addressId && item.UserId == userId, cancellationToken)
                    ?? throw new InvalidOperationException("The selected address could not be found.");
            }
            else if (request.Address is not null)
            {
                ValidateAddress(request.Address);
                if (request.SaveAddress)
                {
                    var savedAddress = await SaveAddressAsync(
                        userId, request.Address, null, cancellationToken);
                    address = await dbContext.CustomerAddresses
                        .SingleAsync(item => item.AddressId == savedAddress.AddressId, cancellationToken);
                }
                else
                {
                    address = new CustomerAddress
                    {
                        UserId = userId,
                        FullName = request.Address.FullName.Trim(),
                        MobileNumber = request.Address.MobileNumber.Trim(),
                        AlternateMobileNumber = NullIfWhiteSpace(request.Address.AlternateMobileNumber),
                        DoorNumber = request.Address.DoorNumber.Trim(),
                        BuildingName = NullIfWhiteSpace(request.Address.BuildingName),
                        StreetName = request.Address.StreetName.Trim(),
                        Area = request.Address.Area.Trim(),
                        Landmark = NullIfWhiteSpace(request.Address.Landmark),
                        City = request.Address.City.Trim(),
                        District = request.Address.District.Trim(),
                        State = request.Address.State.Trim(),
                        PinCode = request.Address.PinCode.Trim(),
                        Country = string.IsNullOrWhiteSpace(request.Address.Country)
                            ? "India"
                            : request.Address.Country.Trim(),
                        DeliveryInstructions = NullIfWhiteSpace(request.Address.DeliveryInstructions)
                    };
                }
            }
            else
            {
                throw new InvalidOperationException("A delivery address is required.");
            }
        }

        var quote = await QuoteShippingAsync(
            userId,
            request.CartId,
            request.DeliveryMethod,
            address?.PinCode,
            cancellationToken);
        if (request.DeliveryMethod == "HomeDelivery" && !quote.IsServiceable)
        {
            throw new InvalidOperationException(quote.Message);
        }

        var order = new Order
        {
            OrderNumber = await GenerateOrderNumberAsync(cancellationToken),
            UserId = userId,
            DeliveryMethod = request.DeliveryMethod,
            AddressId = address is { AddressId: > 0 } ? address.AddressId : null,
            DeliveryAddressSnapshot = address is null ? null : JsonSerializer.Serialize(MapAddress(address)),
            Subtotal = quote.Subtotal,
            ShippingFee = quote.ShippingFee,
            Discount = 0m,
            GrandTotal = quote.GrandTotal,
            PaymentMethod = request.PaymentMethod,
            PaymentStatus = request.PaymentMethod == "COD" ? "Pay on Delivery" : "Pending",
            OrderStatus = request.PaymentMethod == "COD" ? "Confirmed" : "Pending Payment",
            IdempotencyKey = request.IdempotencyKey
        };
        dbContext.Orders.Add(order);
        foreach (var item in cart.Items)
        {
            dbContext.OrderItems.Add(new OrderItem
            {
                OrderId = order.OrderId,
                ProductId = item.ProductId,
                ProductName = item.Product.Name,
                ProductImage = item.Product.ImageUrl,
                Quantity = item.Quantity,
                UnitPrice = item.Product.Price,
                LineTotal = item.Product.Price * item.Quantity
            });
        }

        var payment = new Payment
        {
            OrderId = order.OrderId,
            PaymentGateway = request.PaymentMethod == "COD" ? "Cash" : "Razorpay",
            Amount = order.GrandTotal,
            PaymentMethod = request.PaymentMethod,
            PaymentStatus = request.PaymentMethod == "COD" ? "Pay on Delivery" : "Pending"
        };
        dbContext.Payments.Add(payment);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (request.PaymentMethod == "Razorpay")
        {
            var (gatewayOrderId, keyId) = await CreateRazorpayOrderAsync(order, cancellationToken);
            payment.GatewayOrderId = gatewayOrderId;
            payment.TransactionReference = gatewayOrderId;
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PlaceOrderResultDto(order.OrderId, order.OrderNumber, order.PaymentStatus,
                order.OrderStatus, order.GrandTotal, gatewayOrderId, keyId);
        }

        await ClearUserCartAsync(userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PlaceOrderResultDto(order.OrderId, order.OrderNumber, order.PaymentStatus,
            order.OrderStatus, order.GrandTotal, null, null);
    }

    public async Task<OrderSummaryDto?> GetOrderAsync(
        string userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        var order = await GetOrderQuery(userId)
            .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
        return order is null ? null : await MapOrderAsync(order, cancellationToken);
    }

    public async Task<IReadOnlyList<OrderSummaryDto>> GetOrdersAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        var orders = await GetOrderQuery(userId)
            .OrderByDescending(order => order.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        var result = new List<OrderSummaryDto>(orders.Count);
        foreach (var order in orders)
        {
            result.Add(await MapOrderAsync(order, cancellationToken));
        }
        return result;
    }

    public async Task<PlaceOrderResultDto> VerifyPaymentAsync(
        string userId, VerifyPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var order = await dbContext.Orders
            .Include(item => item.Payments)
            .SingleOrDefaultAsync(item => item.OrderId == request.OrderId && item.UserId == userId, cancellationToken)
            ?? throw new InvalidOperationException("The order could not be found.");

        var secret = configuration["Razorpay:KeySecret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("Razorpay secret key is not configured.");
        }
        var expected = HmacSha256($"{request.RazorpayOrderId}|{request.RazorpayPaymentId}", secret);
        if (!FixedTimeEquals(expected, request.RazorpaySignature))
        {
            throw new InvalidOperationException("The Razorpay payment signature is invalid.");
        }

        var payment = order.Payments.FirstOrDefault(item => item.GatewayOrderId == request.RazorpayOrderId)
            ?? throw new InvalidOperationException("The Razorpay transaction could not be found.");
        if (payment.PaymentStatus == "Paid")
        {
            return await MapPlaceResultAsync(order, cancellationToken);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        payment.GatewayPaymentId = request.RazorpayPaymentId;
        payment.PaymentStatus = "Paid";
        payment.TransactionReference = request.RazorpayPaymentId;
        payment.UpdatedAtUtc = DateTimeOffset.UtcNow;
        order.PaymentStatus = "Paid";
        order.OrderStatus = "Confirmed";
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await ClearUserCartAsync(userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await MapPlaceResultAsync(order, cancellationToken);
    }

    public object GetShopPickup()
    {
        return new
        {
            Name = configuration["Shop:Name"] ?? "Yaara Frames & Gifts",
            Address = configuration["Shop:Address"],
            ContactNumber = configuration["Shop:ContactNumber"],
            BusinessHours = configuration["Shop:BusinessHours"],
            PickupInstructions = configuration["Shop:PickupInstructions"]
        };
    }

    private IQueryable<Cart> LoadCartQuery() => dbContext.Carts
        .AsNoTracking()
        .Include(cart => cart.Items)
        .ThenInclude(item => item.Product);

    private async Task<Cart?> LoadCartAsync(
        Guid cartId,
        string userId,
        CancellationToken cancellationToken)
    {
        return await LoadCartQuery()
            .SingleOrDefaultAsync(
                cart => cart.Id == cartId && cart.UserId == userId,
                cancellationToken);
    }

    private async Task ClearUserCartAsync(string userId, CancellationToken cancellationToken)
    {
        var cartId = await dbContext.Carts
            .Where(cart => cart.UserId == userId)
            .Select(cart => (Guid?)cart.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (cartId is not Guid id)
        {
            return;
        }

        await dbContext.CartItems
            .Where(item => item.CartId == id)
            .ExecuteDeleteAsync(cancellationToken);
        await dbContext.Carts
            .Where(cart => cart.Id == id)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(cart => cart.UpdatedAtUtc, DateTime.UtcNow),
                cancellationToken);
    }

    private async Task<ShippingRule?> FindShippingRuleAsync(
        string pinCode, CancellationToken cancellationToken)
    {
        var rules = await dbContext.ShippingRules
            .AsNoTracking()
            .Where(rule => rule.IsActive)
            .ToListAsync(cancellationToken);
        return rules
            .Where(rule => rule.PinCode == pinCode
                || (rule.PinCode.EndsWith('*') && pinCode.StartsWith(rule.PinCode[..^1], StringComparison.Ordinal)))
            .OrderByDescending(rule => rule.PinCode.Length)
            .FirstOrDefault();
    }

    private decimal ConfigurationThreshold()
    {
        return decimal.TryParse(configuration["Shipping:FreeShippingThreshold"],
            NumberStyles.Number, CultureInfo.InvariantCulture, out var threshold) && threshold >= 0
            ? threshold
            : DefaultFreeShippingThreshold;
    }

    private async Task<(string GatewayOrderId, string? KeyId)> CreateRazorpayOrderAsync(
        Order order, CancellationToken cancellationToken)
    {
        var keyId = configuration["Razorpay:KeyId"];
        var keySecret = configuration["Razorpay:KeySecret"];
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(keySecret))
        {
            throw new InvalidOperationException(
                "Razorpay Key ID and Key Secret must be configured before online payments.");
        }

        var amountPaise = Convert.ToInt64(decimal.Round(order.GrandTotal, 2, MidpointRounding.AwayFromZero) * 100m);
        var payload = new
        {
            amount = amountPaise,
            currency = "INR",
            receipt = order.OrderNumber,
            payment_capture = 1
        };
        var client = httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.razorpay.com/v1/orders");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keyId}:{keySecret}")));
        request.Content = JsonContent.Create(payload);
        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Razorpay could not create a payment order.");
        }
        using var document = JsonDocument.Parse(body);
        var gatewayOrderId = document.RootElement.GetProperty("id").GetString();
        if (string.IsNullOrWhiteSpace(gatewayOrderId))
        {
            throw new InvalidOperationException("Razorpay returned an invalid payment order.");
        }
        return (gatewayOrderId, keyId);
    }

    private IQueryable<Order> GetOrderQuery(string userId) => dbContext.Orders
        .AsNoTracking()
        .Include(order => order.Items)
        .Include(order => order.Payments)
        .Where(order => order.UserId == userId);

    private async Task<OrderSummaryDto> MapOrderAsync(
        Order order, CancellationToken cancellationToken)
    {
        var estimate = 0;
        if (order.DeliveryMethod == "HomeDelivery")
        {
            CustomerAddressDto? address = null;
            if (order.AddressId is int addressId)
            {
                address = await GetAddressSnapshotAsync(addressId, cancellationToken);
            }
            if (address is not null)
            {
                var rule = await FindShippingRuleAsync(address.PinCode, cancellationToken);
                estimate = rule?.EstimatedDeliveryDays ?? 0;
            }
        }
        var gatewayOrderId = order.Payments
            .Where(payment => payment.GatewayOrderId is not null)
            .OrderByDescending(payment => payment.CreatedAtUtc)
            .Select(payment => payment.GatewayOrderId)
            .FirstOrDefault();
        return new OrderSummaryDto(
            order.OrderId,
            order.OrderNumber,
            order.CreatedAtUtc,
            order.Subtotal,
            order.ShippingFee,
            order.Discount,
            order.GrandTotal,
            order.DeliveryMethod,
            order.DeliveryAddressSnapshot,
            order.PaymentMethod,
            order.PaymentStatus,
            order.OrderStatus,
            order.Items.Select(item => new CheckoutItemDto(
                item.ProductId, item.ProductName, item.ProductImage,
                item.Quantity, item.UnitPrice, item.LineTotal)).ToArray(),
            estimate == 0 ? null : estimate,
            gatewayOrderId);
    }

    private async Task<CustomerAddressDto?> GetAddressSnapshotAsync(
        int addressId, CancellationToken cancellationToken)
    {
        var address = await dbContext.CustomerAddresses.AsNoTracking()
            .SingleOrDefaultAsync(item => item.AddressId == addressId, cancellationToken);
        return address is null ? null : MapAddress(address);
    }

    private async Task<PlaceOrderResultDto> MapPlaceResultAsync(
        Order order, CancellationToken cancellationToken)
    {
        var payment = await dbContext.Payments.AsNoTracking()
            .Where(item => item.OrderId == order.OrderId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        return new PlaceOrderResultDto(order.OrderId, order.OrderNumber,
            order.PaymentStatus, order.OrderStatus, order.GrandTotal,
            payment?.GatewayOrderId, configuration["Razorpay:KeyId"]);
    }

    private static async Task<string> GenerateOrderNumberAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        return $"YF-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}".Substring(0, 27).ToUpperInvariant();
    }

    private static void ValidateAddress(CustomerAddressRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.MobileNumber)
            || !System.Text.RegularExpressions.Regex.IsMatch(request.MobileNumber, @"^[6-9][0-9]{9}$")
            || string.IsNullOrWhiteSpace(request.DoorNumber)
            || string.IsNullOrWhiteSpace(request.StreetName)
            || string.IsNullOrWhiteSpace(request.Area)
            || string.IsNullOrWhiteSpace(request.City)
            || string.IsNullOrWhiteSpace(request.District)
            || string.IsNullOrWhiteSpace(request.State)
            || !System.Text.RegularExpressions.Regex.IsMatch(request.PinCode, @"^[1-9][0-9]{5}$"))
        {
            throw new InvalidOperationException(
                "Please provide a complete address with a valid Indian mobile number and 6-digit PIN code.");
        }
        if (!string.IsNullOrWhiteSpace(request.AlternateMobileNumber)
            && !System.Text.RegularExpressions.Regex.IsMatch(request.AlternateMobileNumber, @"^[6-9][0-9]{9}$"))
        {
            throw new InvalidOperationException("Enter a valid alternate Indian mobile number.");
        }
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static CustomerAddressDto MapAddress(CustomerAddress address) => new(
        address.AddressId,
        address.FullName,
        address.MobileNumber,
        address.AlternateMobileNumber,
        address.DoorNumber,
        address.BuildingName,
        address.StreetName,
        address.Area,
        address.Landmark,
        address.City,
        address.District,
        address.State,
        address.PinCode,
        address.Country,
        address.DeliveryInstructions,
        address.IsDefault);

    private static string HmacSha256(string value, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length
            && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}

