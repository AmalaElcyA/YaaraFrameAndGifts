using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using YaaraFramesGifts.Data;
using YaaraFramesGifts.DTOs;
using YaaraFramesGifts.Services;

namespace YaaraFramesGifts.Controllers;

[ApiController]
[Authorize]
[Route("api/checkout")]
public sealed class CheckoutController(
    ICheckoutService checkoutService,
    YaaraDbContext dbContext) : ControllerBase
{
    [HttpGet("addresses")]
    public async Task<ActionResult<IReadOnlyList<CustomerAddressDto>>> Addresses(
        CancellationToken cancellationToken)
    {
        return Ok(await checkoutService.GetAddressesAsync(CurrentUserId, cancellationToken));
    }

    [HttpPost("addresses")]
    public async Task<ActionResult<CustomerAddressDto>> AddAddress(
        CustomerAddressRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var address = await checkoutService.SaveAddressAsync(
                CurrentUserId, request, null, cancellationToken);
            return Ok(address);
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpPut("addresses/{addressId:int}")]
    public async Task<ActionResult<CustomerAddressDto>> UpdateAddress(
        int addressId, CustomerAddressRequest request, CancellationToken cancellationToken)
    {
        var existing = await checkoutService.GetAddressAsync(CurrentUserId, addressId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }
        try
        {
            var address = await checkoutService.SaveAddressAsync(
                CurrentUserId, request, addressId, cancellationToken);
            return Ok(address);
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpDelete("addresses/{addressId:int}")]
    public async Task<IActionResult> DeleteAddress(
        int addressId, CancellationToken cancellationToken)
    {
        await checkoutService.DeleteAddressAsync(CurrentUserId, addressId, cancellationToken);
        return NoContent();
    }

    [HttpPost("addresses/{addressId:int}/default")]
    public async Task<IActionResult> SetDefaultAddress(
        int addressId, CancellationToken cancellationToken)
    {
        try
        {
            await checkoutService.SetDefaultAddressAsync(CurrentUserId, addressId, cancellationToken);
            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
    }

    [HttpGet("quote")]
    public async Task<ActionResult<ShippingQuoteDto>> Quote(
        [FromQuery] Guid cartId,
        [FromQuery] string deliveryMethod = "HomeDelivery",
        [FromQuery] string? pinCode = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await checkoutService.QuoteShippingAsync(
            CurrentUserId,
            cartId, deliveryMethod, pinCode, cancellationToken));
    }

    [HttpGet("shop-pickup")]
    [AllowAnonymous]
    public IActionResult ShopPickup() => Ok(checkoutService.GetShopPickup());

    [HttpPost("orders")]
    public async Task<ActionResult<PlaceOrderResultDto>> PlaceOrder(
        PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await checkoutService.PlaceOrderAsync(CurrentUserId, request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpPost("payments/verify")]
    public async Task<ActionResult<PlaceOrderResultDto>> VerifyPayment(
        VerifyPaymentRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await checkoutService.VerifyPaymentAsync(CurrentUserId, request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpGet("orders")]
    public async Task<ActionResult<IReadOnlyList<OrderSummaryDto>>> Orders(
        CancellationToken cancellationToken)
    {
        return Ok(await checkoutService.GetOrdersAsync(CurrentUserId, cancellationToken));
    }

    [HttpGet("orders/{orderId:guid}")]
    public async Task<ActionResult<OrderSummaryDto>> Order(
        Guid orderId, CancellationToken cancellationToken)
    {
        var order = await checkoutService.GetOrderAsync(CurrentUserId, orderId, cancellationToken);
        return order is null ? NotFound() : Ok(order);
    }

    [HttpPost("webhooks/razorpay")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> RazorpayWebhook(
        [FromServices] IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var secret = configuration["Razorpay:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        using var reader = new StreamReader(Request.Body);
        var body = reader.ReadToEnd();
        var signature = Request.Headers["X-Razorpay-Signature"].ToString();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        var valid = signature.Length == expected.Length
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(signature),
                Encoding.UTF8.GetBytes(expected));
        if (!valid)
        {
            return Unauthorized();
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var paymentEntity = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
            var paymentId = paymentEntity.GetProperty("id").GetString();
            var orderId = paymentEntity.GetProperty("order_id").GetString();
            var status = paymentEntity.GetProperty("status").GetString();
            if (!string.IsNullOrWhiteSpace(orderId) && !string.IsNullOrWhiteSpace(paymentId))
            {
                var payment = await dbContext.Payments
                    .Include(item => item.Order)
                    .SingleOrDefaultAsync(item => item.GatewayOrderId == orderId, cancellationToken);
                if (payment is not null)
                {
                    if (payment.GatewayPaymentId is null)
                    {
                        payment.GatewayPaymentId = paymentId;
                    }
                    if (string.Equals(status, "captured", StringComparison.OrdinalIgnoreCase))
                    {
                        await using var transaction = await dbContext.Database.BeginTransactionAsync(
                            cancellationToken);
                        payment.PaymentStatus = "Paid";
                        payment.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        payment.Order.PaymentStatus = "Paid";
                        payment.Order.OrderStatus = "Confirmed";
                        payment.Order.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        await dbContext.SaveChangesAsync(cancellationToken);

                        var cartId = await dbContext.Carts
                            .Where(cart => cart.UserId == payment.Order.UserId)
                            .Select(cart => (Guid?)cart.Id)
                            .SingleOrDefaultAsync(cancellationToken);
                        if (cartId is Guid ownedCartId)
                        {
                            await dbContext.CartItems
                                .Where(item => item.CartId == ownedCartId)
                                .ExecuteDeleteAsync(cancellationToken);
                            await dbContext.Carts
                                .Where(cart => cart.Id == ownedCartId)
                                .ExecuteUpdateAsync(
                                    setters => setters.SetProperty(cart => cart.UpdatedAtUtc, DateTime.UtcNow),
                                    cancellationToken);
                        }

                        await transaction.CommitAsync(cancellationToken);
                    }
                }
            }
        }
        catch (JsonException)
        {
            return BadRequest();
        }
        return Ok();
    }

    private string CurrentUserId
        => User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated customer ID claim is missing.");
}
