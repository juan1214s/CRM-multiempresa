using Crm.Domain;

namespace Crm.Application;

// La persona detrás de la petición. Es null cuando la petición llega con una API key:
// una integración actúa en nombre de la empresa, no de un usuario.
public interface ICurrentUser
{
    long? UserId { get; }
    UserRole? Role { get; }
}
