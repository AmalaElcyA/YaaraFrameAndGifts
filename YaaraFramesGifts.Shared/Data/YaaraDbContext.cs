using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Data;

public sealed class YaaraDbContext(DbContextOptions<YaaraDbContext> options)
    : IdentityDbContext<CustomerUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<PhoneOtpChallenge> PhoneOtpChallenges => Set<PhoneOtpChallenge>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<ShippingRule> ShippingRules => Set<ShippingRule>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CustomerUser>().ToTable("Users");
        modelBuilder.Entity<IdentityRole>(entity =>
        {
            entity.ToTable("Roles");
            entity.HasData(
                new IdentityRole
                {
                    Id = "db82b357-b6e8-4be6-b014-55da705f0d26",
                    Name = "Customer",
                    NormalizedName = "CUSTOMER",
                    ConcurrencyStamp = "f812b14d-03c7-41cc-8908-e0d307928ce0"
                },
                new IdentityRole
                {
                    Id = "ab8bce6a-e2d3-4f13-a98c-af1e0a01e7cb",
                    Name = "Support",
                    NormalizedName = "SUPPORT",
                    ConcurrencyStamp = "24618826-d081-4ab7-9e03-dd2b842be04a"
                });
        });
        modelBuilder.Entity<IdentityRoleClaim<string>>().ToTable("RoleClaims");
        modelBuilder.Entity<IdentityUserClaim<string>>().ToTable("UserClaims");
        modelBuilder.Entity<IdentityUserLogin<string>>().ToTable("UserLogins");
        modelBuilder.Entity<IdentityUserRole<string>>().ToTable("UserRoles");
        modelBuilder.Entity<IdentityUserToken<string>>().ToTable("UserTokens");

        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("Categories");
            entity.HasKey(category => category.Slug);

            entity.Property(category => category.Slug).HasMaxLength(64).IsRequired();
            entity.Property(category => category.Name).HasMaxLength(120).IsRequired();
            entity.Property(category => category.Description).HasMaxLength(300);
            entity.Property(category => category.Icon).HasMaxLength(32);
            entity.Property(category => category.AccentColor).HasMaxLength(16);
            entity.Property(category => category.ImageUrl).HasMaxLength(500);

            entity.HasMany(category => category.Products)
                .WithOne(product => product.Category)
                .HasForeignKey(product => product.CategorySlug)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("Products");
            entity.HasKey(product => product.Id);

            entity.Property(product => product.Id).UseIdentityColumn();
            entity.Property(product => product.Name).HasMaxLength(160).IsRequired();
            entity.Property(product => product.Description).HasMaxLength(1000).IsRequired();
            entity.Property(product => product.Price).HasPrecision(18, 2).IsRequired();
            entity.Property(product => product.ImageUrl).HasMaxLength(500).IsRequired();
            entity.Property(product => product.CategorySlug).HasMaxLength(64).IsRequired();
            entity.Property(product => product.Badge).HasMaxLength(32);
            entity.Property(product => product.IsPersonalized).IsRequired();

            entity.HasIndex(product => product.CategorySlug);
            entity.HasIndex(product => product.Badge);

            entity.HasMany(product => product.CartItems)
                .WithOne(cartItem => cartItem.Product)
                .HasForeignKey(cartItem => cartItem.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Cart>(entity =>
        {
            entity.ToTable("Carts");
            entity.HasKey(cart => cart.Id);

            entity.Property(cart => cart.Id).ValueGeneratedNever();
            entity.Property(cart => cart.UserId).HasMaxLength(450);
            entity.Property(cart => cart.CreatedAtUtc).HasColumnType("datetime2").IsRequired();
            entity.Property(cart => cart.UpdatedAtUtc).HasColumnType("datetime2").IsRequired();

            entity.HasIndex(cart => cart.UserId)
                .IsUnique()
                .HasFilter("[UserId] IS NOT NULL");
            entity.HasOne(cart => cart.User)
                .WithOne(user => user.Cart)
                .HasForeignKey<Cart>(cart => cart.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(cart => cart.Items)
                .WithOne(cartItem => cartItem.Cart)
                .HasForeignKey(cartItem => cartItem.CartId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CartItem>(entity =>
        {
            entity.ToTable("CartItems", table =>
                table.HasCheckConstraint(
                    "CK_CartItems_Quantity_Range",
                    "[Quantity] >= 1 AND [Quantity] <= 99"));
            entity.HasKey(cartItem => cartItem.Id);

            entity.Property(cartItem => cartItem.Id).UseIdentityColumn();
            entity.Property(cartItem => cartItem.CartId).IsRequired();
            entity.Property(cartItem => cartItem.ProductId).IsRequired();
            entity.Property(cartItem => cartItem.Quantity).IsRequired();

            entity.HasIndex(cartItem => new { cartItem.CartId, cartItem.ProductId }).IsUnique();
        });

        modelBuilder.Entity<AdminUser>(entity =>
        {
            entity.ToTable("AdminUsers");
            entity.HasKey(admin => admin.Id);

            entity.Property(admin => admin.Id).UseIdentityColumn();
            entity.Property(admin => admin.Username).HasMaxLength(100).IsRequired();
            entity.Property(admin => admin.NormalizedUsername).HasMaxLength(100).IsRequired();
            entity.Property(admin => admin.PasswordHash).HasMaxLength(500).IsRequired();
            entity.Property(admin => admin.FullName).HasMaxLength(160).IsRequired();
            entity.Property(admin => admin.Email).HasMaxLength(254).IsRequired();
            entity.Property(admin => admin.SecurityStamp).HasMaxLength(32).IsRequired();
            entity.Property(admin => admin.IsActive).IsRequired();
            entity.Property(admin => admin.CreatedDate).HasColumnType("datetime2").IsRequired();
            entity.Property(admin => admin.UpdatedDate).HasColumnType("datetime2").IsRequired();

            entity.HasIndex(admin => admin.NormalizedUsername).IsUnique();
        });

        modelBuilder.Entity<CustomerUser>(entity =>
        {
            entity.Property(user => user.FullName).HasMaxLength(160).IsRequired();
            entity.Property(user => user.ProfilePictureUrl).HasMaxLength(500);
            entity.Property(user => user.RegistrationMethod).HasMaxLength(32).IsRequired();
            entity.Property(user => user.CreatedAtUtc).HasColumnType("datetimeoffset").IsRequired();
            entity.HasIndex(user => user.NormalizedEmail)
                .IsUnique()
                .HasFilter("[NormalizedEmail] IS NOT NULL");
            entity.HasIndex(user => user.PhoneNumber)
                .IsUnique()
                .HasFilter("[PhoneNumber] IS NOT NULL");
        });

        modelBuilder.Entity<PhoneOtpChallenge>(entity =>
        {
            entity.ToTable("PhoneOtpChallenges");
            entity.HasKey(challenge => challenge.Id);
            entity.Property(challenge => challenge.Id).ValueGeneratedNever();
            entity.Property(challenge => challenge.PhoneNumber).HasMaxLength(16).IsRequired();
            entity.Property(challenge => challenge.Purpose).HasMaxLength(32).IsRequired();
            entity.Property(challenge => challenge.UserId).HasMaxLength(450);
            entity.Property(challenge => challenge.CodeHash).HasMaxLength(500).IsRequired();
            entity.Property(challenge => challenge.ExpiresAtUtc).HasColumnType("datetimeoffset").IsRequired();
            entity.Property(challenge => challenge.LastSentAtUtc).HasColumnType("datetimeoffset").IsRequired();
            entity.Property(challenge => challenge.WindowStartedAtUtc).HasColumnType("datetimeoffset").IsRequired();
            entity.Property(challenge => challenge.RowVersion).IsRowVersion();
            entity.HasIndex(challenge => new { challenge.PhoneNumber, challenge.Purpose }).IsUnique();
            entity.HasIndex(challenge => challenge.ExpiresAtUtc);
        });

        modelBuilder.Entity<CustomerAddress>(entity =>
        {
            entity.ToTable("CustomerAddresses");
            entity.HasKey(address => address.AddressId);
            entity.Property(address => address.AddressId).UseIdentityColumn();
            entity.Property(address => address.UserId).HasMaxLength(450).IsRequired();
            entity.Property(address => address.FullName).HasMaxLength(160).IsRequired();
            entity.Property(address => address.MobileNumber).HasMaxLength(16).IsRequired();
            entity.Property(address => address.AlternateMobileNumber).HasMaxLength(16);
            entity.Property(address => address.PinCode).HasMaxLength(6).IsRequired();
            entity.Property(address => address.Country).HasMaxLength(64).IsRequired();
            entity.HasIndex(address => address.UserId)
                .IsUnique()
                .HasFilter("[IsDefault] = 1");
            entity.HasOne(address => address.User)
                .WithMany(user => user.Addresses)
                .HasForeignKey(address => address.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShippingRule>(entity =>
        {
            entity.ToTable("ShippingRules");
            entity.HasKey(rule => rule.ShippingRuleId);
            entity.Property(rule => rule.PinCode).HasMaxLength(6).IsRequired();
            entity.Property(rule => rule.DeliveryCharge).HasPrecision(18, 2).IsRequired();
            entity.Property(rule => rule.FreeShippingThreshold).HasPrecision(18, 2);
            entity.HasIndex(rule => rule.PinCode);
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.ToTable("Orders");
            entity.HasKey(order => order.OrderId);
            entity.Property(order => order.OrderId).ValueGeneratedNever();
            entity.Property(order => order.OrderNumber).HasMaxLength(32).IsRequired();
            entity.Property(order => order.UserId).HasMaxLength(450).IsRequired();
            entity.Property(order => order.DeliveryAddressSnapshot).HasMaxLength(4000);
            entity.Property(order => order.Subtotal).HasPrecision(18, 2);
            entity.Property(order => order.ShippingFee).HasPrecision(18, 2);
            entity.Property(order => order.Discount).HasPrecision(18, 2);
            entity.Property(order => order.GrandTotal).HasPrecision(18, 2);
            entity.HasIndex(order => order.OrderNumber).IsUnique();
            entity.HasIndex(order => order.IdempotencyKey).IsUnique().HasFilter("[IdempotencyKey] IS NOT NULL");
            entity.HasIndex(order => new { order.UserId, order.CreatedAtUtc });
            entity.HasOne(order => order.User)
                .WithMany(user => user.Orders)
                .HasForeignKey(order => order.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(order => order.Address)
                .WithMany()
                .HasForeignKey(order => order.AddressId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasMany(order => order.Items)
                .WithOne(item => item.Order)
                .HasForeignKey(item => item.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(order => order.Payments)
                .WithOne(payment => payment.Order)
                .HasForeignKey(payment => payment.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.ToTable("OrderItems");
            entity.HasKey(item => item.OrderItemId);
            entity.Property(item => item.OrderItemId).UseIdentityColumn();
            entity.Property(item => item.ProductName).HasMaxLength(160).IsRequired();
            entity.Property(item => item.ProductImage).HasMaxLength(500).IsRequired();
            entity.Property(item => item.UnitPrice).HasPrecision(18, 2);
            entity.Property(item => item.LineTotal).HasPrecision(18, 2);
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("Payments");
            entity.HasKey(payment => payment.PaymentId);
            entity.Property(payment => payment.PaymentId).ValueGeneratedNever();
            entity.Property(payment => payment.GatewayOrderId).HasMaxLength(128);
            entity.Property(payment => payment.GatewayPaymentId).HasMaxLength(128);
            entity.Property(payment => payment.TransactionReference).HasMaxLength(256);
            entity.Property(payment => payment.Amount).HasPrecision(18, 2);
            entity.HasIndex(payment => payment.GatewayOrderId);
            entity.HasIndex(payment => payment.GatewayPaymentId).IsUnique().HasFilter("[GatewayPaymentId] IS NOT NULL");
        });
    }
}
