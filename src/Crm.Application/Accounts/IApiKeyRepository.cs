using Crm.Domain;

namespace Crm.Application;

public interface IApiKeyRepository
{
    void Add(ApiKey apiKey);

    // Busca sin filtro por cuenta: es justo la consulta que averigua cuál es la cuenta.
    Task<ApiKey?> FindActiveByHashAsync(string keyHash, CancellationToken cancellationToken = default);
}
