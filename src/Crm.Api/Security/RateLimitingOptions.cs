namespace Crm.Api;

// Sección RateLimiting de la configuración. Se lee en cada petición (IOptionsMonitor), no al arrancar:
// así un cambio de appsettings se aplica sin reiniciar y las pruebas pueden poner límites bajos.
// Un límite cambiado empieza a valer en la ventana siguiente de cada contador.
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    // Todo /api con una API key: cada key tiene su propio contador.
    public RateLimitRule ApiKey { get; set; } = new() { PermitLimit = 600, WindowSeconds = 60 };

    // Todo /api con la cookie de sesión: cada usuario tiene su propio contador.
    public RateLimitRule Session { get; set; } = new() { PermitLimit = 300, WindowSeconds = 60 };

    // Las rutas que se usan sin credencial (login, aceptar invitación, alta de empresas): contador por IP.
    public RateLimitRule AnonymousIp { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
}

public sealed class RateLimitRule
{
    // Peticiones permitidas por ventana. La siguiente responde 429.
    public int PermitLimit { get; set; }

    // Duración de la ventana fija: al terminar, el contador vuelve a cero.
    public int WindowSeconds { get; set; }
}
