namespace YaaraFramesGifts.Models;

public sealed class Order
{
    public Guid OrderId { get; set; } = Guid.NewGuid();
    public string OrderNumber { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string DeliveryMethod { get; set; } = "HomeDelivery";
    public int? AddressId { get; set; }
    public string? DeliveryAddressSnapshot { get; set; }
    public decimal Subtotal { get; set; }
    public decimal ShippingFee { get; set; }
    public decimal Discount { get; set; }
    public decimal GrandTotal { get; set; }
    public string PaymentMethod { get; set; } = "COD";
    public string PaymentStatus { get; set; } = "Pending";
    public string OrderStatus { get; set; } = "Confirmed";
    public string? IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public CustomerUser User { get; set; } = null!;
    public CustomerAddress? Address { get; set; }
    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}
