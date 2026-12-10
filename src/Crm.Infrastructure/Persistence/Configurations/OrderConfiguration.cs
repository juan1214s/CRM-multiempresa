using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        // La base valida los importes por su cuenta: si el código tiene un error, el CHECK lo frena.
        builder.ToTable("orders", t =>
        {
            t.HasCheckConstraint("orders_status_check", EnumCheck.Sql<OrderStatus>("status"));
            t.HasCheckConstraint("orders_subtotal_check", "subtotal >= 0");
            t.HasCheckConstraint("orders_tax_check", "tax >= 0");
            t.HasCheckConstraint("orders_shipping_cost_check", "shipping_cost >= 0");
            t.HasCheckConstraint("orders_discount_total_check", "discount_total >= 0");
            t.HasCheckConstraint("orders_total_check", "total >= 0");
            t.HasCheckConstraint("orders_check", "total = subtotal + tax + shipping_cost - discount_total");
        });
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).UseIdentityAlwaysColumn();
        // Id de la orden en la tienda.
        builder.Property(o => o.ExternalId).HasMaxLength(Order.ExternalIdMaxLength).IsRequired();
        builder.Property(o => o.Status).HasMaxLength(20).HasDefaultValue(OrderStatus.Pending);
        builder.Property(o => o.Currency).HasMaxLength(3).IsRequired();
        // Id del pago en la pasarela (nunca datos de tarjeta).
        builder.Property(o => o.PaymentReference).HasMaxLength(Order.PaymentReferenceMaxLength);
        builder.Property(o => o.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(o => o.UpdatedAt).HasDefaultValueSql("now()");

        // numeric(12,2): decimal exacto, nunca double.
        builder.Property(o => o.Subtotal).HasPrecision(12, 2);
        builder.Property(o => o.Tax).HasPrecision(12, 2).HasDefaultValueSql("0");
        builder.Property(o => o.ShippingCost).HasPrecision(12, 2).HasDefaultValueSql("0");
        builder.Property(o => o.DiscountTotal).HasPrecision(12, 2).HasDefaultValueSql("0");
        builder.Property(o => o.Total).HasPrecision(12, 2);

        builder.HasOne<Account>().WithMany().HasForeignKey(o => o.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.Restrict);

        // La misma orden no se registra dos veces.
        builder.HasIndex(o => new { o.AccountId, o.ExternalId }).IsUnique()
            .HasDatabaseName("orders_account_id_external_id_key");
        builder.HasIndex(o => new { o.CustomerId, o.PlacedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_orders_customer");
        builder.HasIndex(o => new { o.AccountId, o.PlacedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_orders_account_placed");
        // Filtro por fecha de modificación.
        builder.HasIndex(o => new { o.AccountId, o.UpdatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_orders_account_updated");
        // Búsqueda por id del pago.
        builder.HasIndex(o => new { o.AccountId, o.PaymentReference })
            .HasFilter("payment_reference IS NOT NULL").HasDatabaseName("ix_orders_account_payment_ref");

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
        builder.ToTable("order_items", t =>
        {
            t.HasCheckConstraint("order_items_unit_price_check", "unit_price >= 0");
            t.HasCheckConstraint("order_items_quantity_check", "quantity > 0");
            t.HasCheckConstraint("order_items_line_total_check", "line_total >= 0");
            t.HasCheckConstraint("order_items_check", "line_total = unit_price * quantity");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).UseIdentityAlwaysColumn();
        builder.Property(i => i.Sku).HasMaxLength(OrderItem.SkuMaxLength).IsRequired();
        // Foto del nombre al momento de comprar.
        builder.Property(i => i.ProductName).HasMaxLength(OrderItem.ProductNameMaxLength).IsRequired();
        builder.Property(i => i.UnitPrice).HasPrecision(12, 2);
        builder.Property(i => i.LineTotal).HasPrecision(12, 2);
        builder.HasIndex(i => i.OrderId).HasDatabaseName("ix_order_items_order");
    }
}
