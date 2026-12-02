namespace YaaraFramesGifts.Models;

public sealed class Cart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? UserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public CustomerUser? User { get; set; }
    public ICollection<CartItem> Items { get; set; } = new List<CartItem>();
}
