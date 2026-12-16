using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure;

internal sealed class WebhookSubscriptionConfiguration : IEntityTypeConfiguration<WebhookSubscription>
{
    public void Configure(EntityTypeBuilder<WebhookSubscription> builder)
    {
        builder.ToTable("webhook_subscriptions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).UseIdentityAlwaysColumn();
        builder.Property(s => s.Url).HasMaxLength(WebhookSubscription.UrlMaxLength).IsRequired();
        // Por ejemplo {customer.created,tag.added} o {*}.
        builder.Property(s => s.EventTypes).HasColumnType("text[]").IsRequired();
        // Firma HMAC: hay que poder leerlo para firmar, por eso no es un hash.
        builder.Property(s => s.Secret).HasMaxLength(100).IsRequired();
        // Centinela en true por lo mismo que users.active (ver UserConfiguration).
        builder.Property(s => s.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(s => s.CreatedAt).HasDefaultValueSql("now()");
        builder.HasOne<Account>().WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.AccountId).HasFilter("active").HasDatabaseName("ix_webhook_subs_account");
    }
}

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.ToTable("webhook_deliveries", t =>
            t.HasCheckConstraint("webhook_deliveries_status_check", EnumCheck.Sql<WebhookDeliveryStatus>("status")));
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).UseIdentityAlwaysColumn();
        builder.Property(d => d.Status).HasMaxLength(20).HasDefaultValue(WebhookDeliveryStatus.Pending);
        builder.Property(d => d.Attempt).HasDefaultValue(0);
        builder.Property(d => d.ResponseBody).HasMaxLength(WebhookDelivery.ResponseBodyMaxLength);
        builder.Property(d => d.CreatedAt).HasDefaultValueSql("now()");
        // Token de concurrencia sobre xmin, la columna de sistema que Postgres cambia en cada UPDATE (no se crea
        // ninguna columna). Si dos procesos intentan la misma entrega a la vez, el segundo en guardar recibe un
        // conflicto en vez de pisar el resultado del primero.
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        builder.HasOne(d => d.Event).WithMany().HasForeignKey(d => d.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(d => d.Subscription).WithMany().HasForeignKey(d => d.SubscriptionId).OnDelete(DeleteBehavior.Cascade);

        // Un evento no se encola dos veces para la misma suscripción.
        builder.HasIndex(d => new { d.EventId, d.SubscriptionId }).IsUnique()
            .HasDatabaseName("webhook_deliveries_event_id_subscription_id_key");
        // Lo que el dispatcher tiene que intentar: solo las pendientes.
        builder.HasIndex(d => d.NextRetryAt).HasFilter("status = 'pending'").HasDatabaseName("ix_deliveries_due");
        builder.HasIndex(d => d.SubscriptionId).HasDatabaseName("ix_deliveries_subscription");
    }
}
