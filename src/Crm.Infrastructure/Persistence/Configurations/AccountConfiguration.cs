using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).UseIdentityAlwaysColumn();
        builder.Property(a => a.Name).HasMaxLength(Account.NameMaxLength).IsRequired();
        // Una moneda por empresa: las órdenes deben usarla.
        builder.Property(a => a.Currency).HasMaxLength(3).IsRequired().HasDefaultValue("USD");
        builder.Property(a => a.CreatedAt).HasDefaultValueSql("now()");
    }
}
