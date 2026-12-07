namespace Crm.Application;

// Contador de intentos de login por email (exista o no el usuario). Escribe al instante,
// fuera de IUnitOfWork: el intento debe quedar contado aunque la petición falle después.
public interface ILoginAttemptRepository
{
    // Cuenta el intento antes de verificar la contraseña, de forma atómica.
    // Devuelve hasta cuándo está bloqueado el email, o null si este intento puede verificarse.
    Task<DateTimeOffset?> RegisterAttemptAsync(string email, DateTimeOffset now, CancellationToken cancellationToken = default);

    // Tras un login correcto, o cuando un admin restablece el acceso.
    Task ResetAsync(string email, CancellationToken cancellationToken = default);
}
