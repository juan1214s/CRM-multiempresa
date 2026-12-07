namespace Crm.Domain;

// Límite de intentos de login por email. Las reglas se aplican en una sola sentencia SQL atómica
// (ver LoginAttemptRepository) para que las peticiones simultáneas no se cuelen antes del bloqueo;
// estas constantes son la única fuente de los números y se pasan como parámetros.
public static class LoginThrottle
{
    // Intentos que se dejan verificar. El siguiente, si ninguno fue correcto, bloquea el email.
    public const int MaxAttempts = 5;

    // El bloqueo no se alarga con nuevos intentos: si no, bastaría un intento cada pocos minutos
    // para dejar fuera a la persona para siempre.
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // Una fila sin actividad durante este tiempo se borra. Como mucho regala MaxAttempts - 1
    // intentos al día, muchos menos de los que ya permite un ciclo de bloqueo.
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromDays(1);
}
