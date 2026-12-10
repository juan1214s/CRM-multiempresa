using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class CrmTaskConfiguration : IEntityTypeConfiguration<CrmTask>
{
    public void Configure(EntityTypeBuilder<CrmTask> builder)
    {
        builder.ToTable("tasks", t => t.HasCheckConstraint("tasks_status_check", EnumCheck.Sql<CrmTaskStatus>("status")));
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).UseIdentityAlwaysColumn();
        builder.Property(t => t.Title).HasMaxLength(CrmTask.TitleMaxLength).IsRequired();
        builder.Property(t => t.Status).HasMaxLength(10).HasDefaultValue(CrmTaskStatus.Open);
        builder.Property(t => t.AssignedTo).HasMaxLength(CrmTask.AssignedToMaxLength);
        builder.Property(t => t.CreatedAt).HasDefaultValueSql("now()");

        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(t => t.CustomerId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => new { t.AccountId, t.Status, t.DueAt }).HasDatabaseName("ix_tasks_account_status");
        builder.HasIndex(t => t.CustomerId).HasDatabaseName("ix_tasks_customer");
    }
}
