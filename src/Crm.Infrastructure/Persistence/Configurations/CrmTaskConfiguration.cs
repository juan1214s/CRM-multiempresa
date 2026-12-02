using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class CrmTaskConfiguration : IEntityTypeConfiguration<CrmTask>
{
    public void Configure(EntityTypeBuilder<CrmTask> builder)
    {
        builder.ToTable("tasks");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).UseIdentityAlwaysColumn();
        builder.Property(t => t.Title).HasMaxLength(CrmTask.TitleMaxLength).IsRequired();
        builder.Property(t => t.Status).HasMaxLength(10);
        builder.Property(t => t.AssignedTo).HasMaxLength(CrmTask.AssignedToMaxLength);
    }
}
