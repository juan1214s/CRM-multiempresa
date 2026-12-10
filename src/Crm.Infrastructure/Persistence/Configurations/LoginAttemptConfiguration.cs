using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

// login_attempts se lee y escribe solo con SQL directo (LoginAttemptRepository), pero la tabla
// tiene que estar en el modelo para que las migraciones la creen y la versionen.
// No es entidad del dominio ni tiene DbSet: nadie la consulta con LINQ.
internal sealed class LoginAttemptRecord
{
    public string Email { get; private set; } = null!;
    public int AttemptCount { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}

internal sealed class LoginAttemptConfiguration : IEntityTypeConfiguration<LoginAttemptRecord>
{
    public void Configure(EntityTypeBuilder<LoginAttemptRecord> builder)
    {
        builder.ToTable("login_attempts");
        builder.HasKey(a => a.Email).HasName("login_attempts_pkey");
        builder.Property(a => a.Email).HasMaxLength(320);
        builder.Property(a => a.AttemptCount).HasDefaultValue(0);
        builder.HasIndex(a => a.UpdatedAt).HasDatabaseName("ix_login_attempts_updated");
    }
}
