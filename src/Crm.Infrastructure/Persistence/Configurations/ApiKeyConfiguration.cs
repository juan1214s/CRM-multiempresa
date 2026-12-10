using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("api_keys");
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).UseIdentityAlwaysColumn();
        builder.Property(k => k.Name).HasMaxLength(ApiKey.NameMaxLength).IsRequired();
        builder.Property(k => k.ReadOnly).HasDefaultValue(false);
        // Null en la key que se crea con el alta de la empresa.
        builder.HasOne<User>().WithMany().HasForeignKey(k => k.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        // SHA-256 en hex: la key en claro nunca se guarda.
        builder.Property(k => k.KeyHash).HasMaxLength(64).IsRequired();
        builder.Property(k => k.Prefix).HasMaxLength(16).IsRequired();
        builder.Property(k => k.Revoked).HasDefaultValue(false);
        builder.Property(k => k.CreatedAt).HasDefaultValueSql("now()");
        builder.HasOne(k => k.Account).WithMany().HasForeignKey(k => k.AccountId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(k => k.AccountId).HasDatabaseName("ix_api_keys_account");
        // El único índice que no estaba en el db/crm.sql original: EF lo pide para toda FK, y sirve
        // para que el RESTRICT al borrar un usuario no recorra todas las keys.
        builder.HasIndex(k => k.CreatedByUserId).HasDatabaseName("ix_api_keys_created_by_user");
        builder.HasIndex(k => k.KeyHash).IsUnique().HasDatabaseName("api_keys_key_hash_key");
    }
}
