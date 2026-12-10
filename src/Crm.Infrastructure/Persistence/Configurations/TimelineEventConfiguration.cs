using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class TimelineEventConfiguration : IEntityTypeConfiguration<TimelineEvent>
{
    public void Configure(EntityTypeBuilder<TimelineEvent> builder)
    {
        builder.ToTable("events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).UseIdentityAlwaysColumn();
        // customer.created, customer.note_added, ...
        builder.Property(e => e.Type).HasMaxLength(TimelineEvent.TypeMaxLength).IsRequired();
        builder.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
        builder.Property(e => e.CreatedAt).HasDefaultValueSql("now()");

        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        // SetNull: el historial de la cuenta sobrevive aunque el cliente se borre de verdad.
        builder.HasOne<Customer>().WithMany().HasForeignKey(e => e.CustomerId).OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(e => new { e.CustomerId, e.CreatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_events_customer");
        builder.HasIndex(e => new { e.AccountId, e.CreatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_events_account_created");
    }
}
