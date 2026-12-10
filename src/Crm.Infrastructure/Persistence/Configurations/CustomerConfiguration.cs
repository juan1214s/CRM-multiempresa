using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("customers", t => t.HasCheckConstraint("customers_status_check", EnumCheck.Sql<CustomerStatus>("status")));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).UseIdentityAlwaysColumn();
        builder.Property(c => c.Email).HasMaxLength(Customer.EmailMaxLength).IsRequired();
        builder.Property(c => c.FirstName).HasMaxLength(Customer.NameMaxLength);
        builder.Property(c => c.LastName).HasMaxLength(Customer.NameMaxLength);
        builder.Property(c => c.Phone).HasMaxLength(Customer.PhoneMaxLength);
        builder.Property(c => c.Status).HasMaxLength(20).HasDefaultValue(CustomerStatus.Active);
        // tracking1..tracking20 (máximo 20 claves).
        builder.Property(c => c.TrackingJson).HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'{}'::jsonb");
        builder.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(c => c.MarketingConsent).HasDefaultValue(false);
        builder.Property(c => c.UpdatedAt).HasDefaultValueSql("now()");

        builder.HasOne<Account>().WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Restrict);

        // Un email por cuenta, pero solo entre clientes no borrados: permite volver a registrarlo.
        builder.HasIndex(c => new { c.AccountId, c.Email }).IsUnique()
            .HasFilter("deleted_at IS NULL").HasDatabaseName("ux_customers_account_email");
        builder.HasIndex(c => new { c.AccountId, c.CreatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_customers_account_created");
        // Filtro por fecha de modificación.
        builder.HasIndex(c => new { c.AccountId, c.UpdatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_customers_account_updated");
        // jsonb_path_ops: más chico que el GIN por defecto y suficiente para @> (búsqueda por tracking).
        builder.HasIndex(c => c.TrackingJson).HasMethod("gin").HasOperators("jsonb_path_ops")
            .HasDatabaseName("ix_customers_tracking");

        // El dominio expone IReadOnlyCollection sobre una lista privada: EF debe escribir
        // en el campo, porque la propiedad no tiene setter ni permite agregar.
        builder.HasMany(c => c.Addresses)
            .WithOne()
            .HasForeignKey(a => a.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Addresses).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(c => c.Tags)
            .WithOne()
            .HasForeignKey(ct => ct.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Tags).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(c => c.Notes)
            .WithOne()
            .HasForeignKey(n => n.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Notes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
