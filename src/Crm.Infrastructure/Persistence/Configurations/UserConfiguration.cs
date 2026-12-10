using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", t => t.HasCheckConstraint("users_role_check", EnumCheck.Sql<UserRole>("role")));
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).UseIdentityAlwaysColumn();
        // En minúsculas y único en todo el sistema: el login no necesita elegir empresa.
        builder.Property(u => u.Email).HasMaxLength(User.EmailMaxLength).IsRequired();
        // PBKDF2; null hasta aceptar la invitación.
        builder.Property(u => u.PasswordHash).HasMaxLength(200);
        builder.Property(u => u.Role).HasMaxLength(10);
        // HasSentinel(true): el valor por defecto de la base es true, y sin esto EF tomaría el false
        // de C# como "no asignado", no lo enviaría y la base guardaría true. Con el centinela en true,
        // EF siempre envía false cuando el usuario está desactivado.
        builder.Property(u => u.Active).HasDefaultValue(true).HasSentinel(true);
        // SHA-256 en hex del token de un solo uso.
        builder.Property(u => u.InvitationTokenHash).HasMaxLength(64);
        // Al subir invalida las sesiones abiertas.
        builder.Property(u => u.SessionVersion).HasDefaultValue(0);
        builder.Property(u => u.CreatedAt).HasDefaultValueSql("now()");
        builder.Ignore(u => u.InvitationPending);
        builder.HasOne(u => u.Account).WithMany().HasForeignKey(u => u.AccountId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(u => u.AccountId).HasDatabaseName("ix_users_account");
        builder.HasIndex(u => u.Email).IsUnique().HasDatabaseName("users_email_key");
        builder.HasIndex(u => u.InvitationTokenHash).IsUnique().HasDatabaseName("users_invitation_token_hash_key");
    }
}
