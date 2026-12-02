using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("customers");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).UseIdentityAlwaysColumn();
        builder.Property(c => c.Email).HasMaxLength(Customer.EmailMaxLength).IsRequired();
        builder.Property(c => c.FirstName).HasMaxLength(Customer.NameMaxLength);
        builder.Property(c => c.LastName).HasMaxLength(Customer.NameMaxLength);
        builder.Property(c => c.Phone).HasMaxLength(Customer.PhoneMaxLength);
        builder.Property(c => c.Status).HasMaxLength(20);
        builder.Property(c => c.TrackingJson).HasColumnType("jsonb").IsRequired();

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
