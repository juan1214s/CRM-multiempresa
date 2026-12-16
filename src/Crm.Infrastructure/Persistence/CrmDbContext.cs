using System.Reflection;
using System.Text;
using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;

namespace Crm.Infrastructure;

public sealed class CrmDbContext(DbContextOptions<CrmDbContext> options, ICurrentAccount currentAccount)
    : DbContext(options), IUnitOfWork, IDataProtectionKeyContext
{
    // Es una propiedad y no un campo capturado en OnModelCreating: el modelo se construye
    // una sola vez y se comparte, pero EF evalúa esta propiedad en cada consulta.
    public long CurrentAccountId => currentAccount.AccountId;

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<User> Users => Set<User>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<TimelineEvent> Events => Set<TimelineEvent>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<CrmTask> Tasks => Set<CrmTask>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    // Las mismas convenciones que la API (camelCase): el payload se muestra tal cual
    // en la línea de tiempo y viaja en el cuerpo de los webhooks.
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web);

    public const string AccountFilter = "Account";
    public const string SoftDeleteFilter = "SoftDelete";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
        ApplyAccountFilters(modelBuilder);
        // Filtro con nombre aparte del de cuenta: una tarea administrativa puede ver
        // los clientes borrados sin saltarse el aislamiento entre empresas.
        modelBuilder.Entity<Customer>().HasQueryFilter(SoftDeleteFilter, c => c.DeletedAt == null);
        // Tablas sin account_id: se aíslan a través de la entidad de la que dependen. Sin esto EF avisa
        // (con razón) que la entidad padre filtrada podría desaparecer bajo una hija sin filtro.
        modelBuilder.Entity<WebhookDelivery>().HasQueryFilter(AccountFilter, d => d.Subscription.AccountId == CurrentAccountId);
        modelBuilder.Entity<CustomerTag>().HasQueryFilter(AccountFilter, ct => ct.Tag.AccountId == CurrentAccountId);
        ApplyLowercaseEnums(modelBuilder);
        ApplySnakeCaseColumnNames(modelBuilder);
        ApplyPostgresConstraintNames(modelBuilder);
    }

    // Se aplica por convención a todo IAccountScoped y no entidad por entidad:
    // una entidad nueva queda aislada sin que nadie tenga que acordarse de hacerlo.
    private void ApplyAccountFilters(ModelBuilder modelBuilder)
    {
        var apply = typeof(CrmDbContext).GetMethod(nameof(ApplyAccountFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(IAccountScoped).IsAssignableFrom(t.ClrType)))
            apply.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
    }

    private void ApplyAccountFilter<T>(ModelBuilder modelBuilder) where T : class, IAccountScoped =>
        modelBuilder.Entity<T>().HasQueryFilter(AccountFilter, e => e.AccountId == CurrentAccountId);

    private static void ApplyLowercaseEnums(ModelBuilder modelBuilder)
    {
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
        {
            if (!property.ClrType.IsEnum)
                continue;
            var converterType = typeof(LowercaseEnumConverter<>).MakeGenericType(property.ClrType);
            property.SetValueConverter((ValueConverter)Activator.CreateInstance(converterType)!);
        }
    }

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveWithDomainEventsAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // La base es la última defensa ante dos peticiones simultáneas que validaron a la vez.
            throw new ConflictException($"Ya existe un registro con esos datos ({pg.ConstraintName}).", ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Solo las entidades con token de concurrencia (hoy, las entregas de webhooks): otro proceso
            // cambió la fila entre que se leyó y se guardó.
            throw new ConflictException("Otro proceso cambió el registro al mismo tiempo.", ex);
        }
    }

    // Outbox: el cambio y su evento se guardan en la misma transacción. Así no puede quedar
    // un cliente sin su historial, ni un evento (y después un webhook) de algo que no se guardó.
    private async Task SaveWithDomainEventsAsync(CancellationToken cancellationToken)
    {
        var raised = ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.DomainEvents.Count > 0)
            .SelectMany(a => a.DomainEvents.Select(domainEvent => (Aggregate: a, Event: domainEvent)))
            .ToList();

        if (raised.Count == 0)
        {
            await base.SaveChangesAsync(cancellationToken);
            return;
        }

        foreach (var aggregate in raised.Select(r => r.Aggregate).Distinct())
            aggregate.ClearDomainEvents();

        // Si quien llama ya abrió una transacción, la reutilizo y le dejo a él el commit.
        await using var ownTransaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Primer guardado: el cambio en sí. Hace falta antes de crear los eventos
        // porque un cliente nuevo no tiene Id hasta que Postgres lo genera.
        await base.SaveChangesAsync(cancellationToken);

        var timelineEvents = new List<TimelineEvent>(raised.Count);
        foreach (var (aggregate, domainEvent) in raised)
        {
            var accountId = aggregate is IAccountScoped scoped ? scoped.AccountId : CurrentAccountId;
            var payload = JsonSerializer.Serialize(domainEvent.Payload, PayloadJsonOptions);
            var timelineEvent = TimelineEvent.Create(accountId, domainEvent.CustomerId, domainEvent.Type, payload);
            Events.Add(timelineEvent);
            timelineEvents.Add(timelineEvent);
        }

        await EnqueueWebhookDeliveriesAsync(timelineEvents, cancellationToken);

        // Segundo guardado: los eventos y sus entregas. Si falla, el rollback deshace también el primero.
        await base.SaveChangesAsync(cancellationToken);

        if (ownTransaction is not null)
            await ownTransaction.CommitAsync(cancellationToken);
    }

    // Cada evento crea una entrega pendiente por cada suscripción activa de SU cuenta que lo pida.
    // IgnoreQueryFilters más el WHERE explícito: la cuenta sale de los eventos y no de la petición,
    // para que nunca se encole un aviso a la suscripción de otra empresa.
    private async Task EnqueueWebhookDeliveriesAsync(IReadOnlyList<TimelineEvent> timelineEvents, CancellationToken cancellationToken)
    {
        var accountIds = timelineEvents.Select(e => e.AccountId).Distinct().ToList();
        var subscriptions = await WebhookSubscriptions
            .IgnoreQueryFilters()
            .Where(s => s.Active && accountIds.Contains(s.AccountId))
            .ToListAsync(cancellationToken);
        if (subscriptions.Count == 0)
            return;

        var now = DateTimeOffset.UtcNow;
        foreach (var timelineEvent in timelineEvents)
        foreach (var subscription in subscriptions)
            if (subscription.AccountId == timelineEvent.AccountId && subscription.Matches(timelineEvent.Type))
                WebhookDeliveries.Add(WebhookDelivery.Create(timelineEvent, subscription, now));
    }

    // Columnas en snake_case, como se escribe SQL a mano en Postgres (PostalCode → postal_code).
    // Las migraciones crean las columnas con estos nombres.
    private static void ApplySnakeCaseColumnNames(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        foreach (var property in entityType.GetProperties())
            property.SetColumnName(ToSnakeCase(property.Name));
    }

    // Claves primarias y foráneas con el nombre que Postgres les pone por defecto (accounts_pkey,
    // users_account_id_fkey) en vez del de EF (PK_accounts, FK_users_accounts_account_id).
    // Así el esquema de las migraciones es idéntico al que existía cuando se escribía en SQL, y el
    // nombre de la restricción que aparece en un error es el mismo que se ve con \d en psql.
    // Los índices y los CHECK se nombran a mano en cada configuración.
    private static void ApplyPostgresConstraintNames(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var table = entityType.GetTableName();
            if (table is null)
                continue;
            entityType.FindPrimaryKey()?.SetName($"{table}_pkey");
            foreach (var foreignKey in entityType.GetForeignKeys())
                foreignKey.SetConstraintName(
                    $"{table}_{string.Join("_", foreignKey.Properties.Select(p => p.GetColumnName()))}_fkey");
        }
    }

    internal static string ToSnakeCase(string name)
    {
        var sb = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}
