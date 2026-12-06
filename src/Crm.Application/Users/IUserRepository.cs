using Crm.Domain;

namespace Crm.Application;

public interface IUserRepository
{
    void Add(User user);

    // De la cuenta actual, para la API.
    Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken = default);
    Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken = default);

    // Sin filtro por cuenta: estas consultas son justo las que averiguan cuál es la cuenta
    // (login, invitación, sesión), o comprueban que el email sea único en todo el sistema.
    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default);
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<User?> FindByInvitationTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<User?> FindForSessionAsync(long id, CancellationToken cancellationToken = default);
}
