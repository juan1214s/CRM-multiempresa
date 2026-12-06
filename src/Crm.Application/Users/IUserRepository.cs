using Crm.Domain;

namespace Crm.Application;

public interface IUserRepository
{
    void Add(User user);

    // Sin filtro por cuenta: el email es único en todo el sistema, no solo dentro de una empresa.
    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default);
}
