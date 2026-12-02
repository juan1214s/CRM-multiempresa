using System.Reflection;
using System.Text;
using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;

namespace Crm.Infrastructure;

public sealed class CrmDbContext(DbContextOptions<CrmDbContext> options, ICurrentAccount currentAccount)
    : DbContext(options), IUnitOfWork
{
    // Es una propiedad y no un campo capturado en OnModelCreating: el modelo se construye
    // una sola vez y se comparte, pero EF evalúa esta propiedad en cada consulta.
    public long CurrentAccountId => currentAccount.AccountId;

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Customer> Customers => Set<Customer>();

    public const string AccountFilter = "Account";
    public const string SoftDeleteFilter = "SoftDelete";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
        ApplyAccountFilters(modelBuilder);
        // Filtro con nombre aparte del de cuenta: una tarea administrativa puede ver
        // los clientes borrados sin saltarse el aislamiento entre empresas.
        modelBuilder.Entity<Customer>().HasQueryFilter(SoftDeleteFilter, c => c.DeletedAt == null);
        ApplyLowercaseEnums(modelBuilder);
        ApplySnakeCaseColumnNames(modelBuilder);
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
            await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // La base es la última defensa ante dos peticiones simultáneas que validaron a la vez.
            throw new ConflictException($"Ya existe un registro con esos datos ({pg.ConstraintName}).", ex);
        }
    }

    // El esquema vive en db/crm.sql con snake_case y no hay migraciones que lo generen,
    // así que el modelo tiene que adaptarse a los nombres reales de las columnas.
    private static void ApplySnakeCaseColumnNames(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        foreach (var property in entityType.GetProperties())
            property.SetColumnName(ToSnakeCase(property.Name));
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
