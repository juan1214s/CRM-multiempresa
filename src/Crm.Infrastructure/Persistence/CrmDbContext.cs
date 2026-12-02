using System.Text;
using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
        ApplySnakeCaseColumnNames(modelBuilder);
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
