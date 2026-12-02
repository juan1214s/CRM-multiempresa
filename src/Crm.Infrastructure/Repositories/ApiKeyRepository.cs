using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class ApiKeyRepository(CrmDbContext db) : IApiKeyRepository
{
    public void Add(ApiKey apiKey) => db.ApiKeys.Add(apiKey);

    // IgnoreQueryFilters: al autenticar todavía no hay cuenta actual, y el filtro por cuenta
    // (que llega en el paso 2) escondería todas las keys.
    public Task<ApiKey?> FindActiveByHashAsync(string keyHash, CancellationToken cancellationToken = default) =>
        db.ApiKeys
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash && !k.Revoked, cancellationToken);
}
