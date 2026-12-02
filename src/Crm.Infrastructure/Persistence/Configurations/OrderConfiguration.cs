using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).UseIdentityAlwaysColumn();
        builder.Property(o => o.ExternalId).HasMaxLength(Order.ExternalIdMaxLength).IsRequired();
        builder.Property(o => o.Status).HasMaxLength(20);
        builder.Property(o => o.Currency).HasMaxLength(3).IsRequired();
        builder.Property(o => o.PaymentReference).HasMaxLength(Order.PaymentReferenceMaxLength);

        // numeric(12,2) como en db/crm.sql: decimal exacto, nunca double.
        builder.Property(o => o.Subtotal).HasPrecision(12, 2);
        builder.Property(o => o.Tax).HasPrecision(12, 2);
        builder.Property(o => o.ShippingCost).HasPrecision(12, 2);
        builder.Property(o => o.DiscountTotal).HasPrecision(12, 2);
        builder.Property(o => o.Total).HasPrecision(12, 2);

        builder.HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey(i => i.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("order_items");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).UseIdentityAlwaysColumn();
        builder.Property(i => i.Sku).HasMaxLength(OrderItem.SkuMaxLength).IsRequired();
        builder.Property(i => i.ProductName).HasMaxLength(OrderItem.ProductNameMaxLength).IsRequired();
        builder.Property(i => i.UnitPrice).HasPrecision(12, 2);
        builder.Property(i => i.LineTotal).HasPrecision(12, 2);
    }
}
