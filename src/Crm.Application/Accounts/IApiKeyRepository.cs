using Crm.Domain;

namespace Crm.Application;

public interface IApiKeyRepository
{
    void Add(ApiKey apiKey);

    // Busca sin filtro por cuenta: es justo la consulta que averigua cuál es la cuenta.
    Task<ApiKey?> FindActiveByHashAsync(string keyHash, CancellationToken cancellationToken = default);

    // De la cuenta actual, para la API.
    Task<ApiKey?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken cancellationToken = default);
}
