using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class CustomerNoteConfiguration : IEntityTypeConfiguration<CustomerNote>
{
    public void Configure(EntityTypeBuilder<CustomerNote> builder)
    {
        builder.ToTable("customer_notes");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).UseIdentityAlwaysColumn();
        builder.Property(n => n.Body).IsRequired();
        builder.Property(n => n.Author).HasMaxLength(CustomerNote.AuthorMaxLength);
        builder.Property(n => n.CreatedAt).HasDefaultValueSql("now()");
        builder.HasIndex(n => new { n.CustomerId, n.CreatedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_customer_notes_customer");
    }
}
