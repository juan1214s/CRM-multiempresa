namespace Crm.Application;

// Se traduce a 429 con el encabezado Retry-After. El mensaje no dice si el email existe:
// el bloqueo se aplica igual a todos.
public sealed class TooManyAttemptsException(DateTimeOffset retryAt)
    : Exception("Demasiados intentos fallidos. Espera unos minutos antes de volver a intentarlo.")
{
    public DateTimeOffset RetryAt { get; } = retryAt;
}
