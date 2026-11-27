namespace YaaraFramesGifts.Models;

public sealed class ShippingRule
{
    public int ShippingRuleId { get; set; }
    public string PinCode { get; set; } = string.Empty;
    public string? CityOrRegion { get; set; }
    public decimal DeliveryCharge { get; set; }
    public bool IsServiceable { get; set; } = true;
    public decimal? FreeShippingThreshold { get; set; }
    public int? EstimatedDeliveryDays { get; set; }
    public bool IsActive { get; set; } = true;
}
