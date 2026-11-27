using System.ComponentModel.DataAnnotations;

namespace YaaraFramesGifts.DTOs;

public sealed record CustomerAddressDto(
    int AddressId,
    string FullName,
    string MobileNumber,
    string? AlternateMobileNumber,
    string DoorNumber,
    string? BuildingName,
    string StreetName,
    string Area,
    string? Landmark,
    string City,
    string District,
    string State,
    string PinCode,
    string Country,
    string? DeliveryInstructions,
    bool IsDefault);

public sealed class CustomerAddressRequest
{
    [Required, StringLength(160)] public string FullName { get; set; } = string.Empty;
    [Required, RegularExpression(@"^[6-9][0-9]{9}$")] public string MobileNumber { get; set; } = string.Empty;
    [RegularExpression(@"^$|^[6-9][0-9]{9}$")] public string? AlternateMobileNumber { get; set; }
    [Required, StringLength(80)] public string DoorNumber { get; set; } = string.Empty;
    [StringLength(160)] public string? BuildingName { get; set; }
    [Required, StringLength(160)] public string StreetName { get; set; } = string.Empty;
    [Required, StringLength(160)] public string Area { get; set; } = string.Empty;
    [StringLength(160)] public string? Landmark { get; set; }
    [Required, StringLength(100)] public string City { get; set; } = string.Empty;
    [Required, StringLength(100)] public string District { get; set; } = string.Empty;
    [Required, StringLength(100)] public string State { get; set; } = string.Empty;
    [Required, RegularExpression(@"^[1-9][0-9]{5}$")] public string PinCode { get; set; } = string.Empty;
    [StringLength(64)] public string Country { get; set; } = "India";
    [StringLength(500)] public string? DeliveryInstructions { get; set; }
    public bool IsDefault { get; set; }
}

public sealed record ShippingQuoteDto(
    bool IsServiceable,
    decimal ShippingFee,
    decimal GrandTotal,
    decimal Subtotal,
    int? EstimatedDeliveryDays,
    string Message);

public sealed record CheckoutItemDto(
    int ProductId,
    string Name,
    string ImageUrl,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal);

public sealed record CheckoutSummaryDto(
    Guid CartId,
    IReadOnlyList<CheckoutItemDto> Items,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal GrandTotal);

public sealed class PlaceOrderRequest
{
    [Required] public Guid CartId { get; set; }
    [Required] public string DeliveryMethod { get; set; } = "HomeDelivery";
    public int? AddressId { get; set; }
    public CustomerAddressRequest? Address { get; set; }
    public bool SaveAddress { get; set; }
    [Required] public string PaymentMethod { get; set; } = "COD";
    [StringLength(80)] public string? IdempotencyKey { get; set; }
}

public sealed record PlaceOrderResultDto(
    Guid OrderId,
    string OrderNumber,
    string PaymentStatus,
    string OrderStatus,
    decimal GrandTotal,
    string? RazorpayOrderId,
    string? RazorpayKeyId);

public sealed record OrderSummaryDto(
    Guid OrderId,
    string OrderNumber,
    DateTimeOffset CreatedAtUtc,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal GrandTotal,
    string DeliveryMethod,
    string? DeliveryAddressSnapshot,
    string PaymentMethod,
    string PaymentStatus,
    string OrderStatus,
    IReadOnlyList<CheckoutItemDto> Items,
    int? EstimatedDeliveryDays,
    string? RazorpayOrderId);

public sealed class VerifyPaymentRequest
{
    [Required] public Guid OrderId { get; set; }
    [Required] public string RazorpayPaymentId { get; set; } = string.Empty;
    [Required] public string RazorpayOrderId { get; set; } = string.Empty;
    [Required] public string RazorpaySignature { get; set; } = string.Empty;
}
