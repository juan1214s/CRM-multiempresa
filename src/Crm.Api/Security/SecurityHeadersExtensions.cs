using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.Options;

namespace Crm.Api;

public static class SecurityHeadersExtensions
{
    public const string HstsSectionName = "Hsts";

    // HSTS: una vez que el navegador la ve por HTTPS, durante MaxAgeDays no vuelve a intentar HTTP en este
    // dominio (ni en sus subdominios, si IncludeSubDomains), así que nadie en la red (un wifi público) puede
    // rebajar la conexión. Mientras dure, si el certificado falla el navegador no deja entrar ni con el botón
    // de "continuar": por eso empieza en 1 día y se sube (a 365) cuando el HTTPS del dominio ya probó ser estable.
    // MaxAgeDays = 0 le dice al navegador que olvide la regla (sirve para echarse atrás).
    // IncludeSubDomains apagado hasta saber qué subdominios habrá: con él, uno que solo tenga HTTP dejaría de abrir.
    // Sin preload: entrar en la lista de precarga de los navegadores es casi irreversible.
    // Se lee al arrancar: un cambio pide reiniciar. Un valor negativo impide arrancar.
    // La cabecera Server ("Kestrel") se apaga: no aporta nada a quien llama y le dice qué servidor atacar.
    public static WebApplicationBuilder AddCrmSecurityHeaders(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<HstsSettings>()
            .BindConfiguration(HstsSectionName)
            .Validate(s => s.MaxAgeDays >= 0, $"{HstsSectionName}:MaxAgeDays no puede ser negativo.")
            .ValidateOnStart();

        builder.Services.AddOptions<HstsOptions>()
            .Configure<IOptions<HstsSettings>>((o, settings) =>
            {
                o.MaxAge = TimeSpan.FromDays(settings.Value.MaxAgeDays);
                o.IncludeSubDomains = settings.Value.IncludeSubDomains;
                o.Preload = false;
            });

        builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
        return builder;
    }

    // Va justo después de UseForwardedHeaders: detrás del balanceador la petición llega por HTTP y
    // solo X-Forwarded-Proto (de un proxy de confianza) dice que el cliente usó HTTPS, que es cuando HSTS se envía.
    // HSTS solo fuera de Desarrollo: en local se usa HTTP, y el navegador recordaría la regla para localhost.
    // UseHsts además nunca la envía a localhost, 127.0.0.1 ni ::1, ni por HTTP (ahí no tiene efecto).
    public static IApplicationBuilder UseCrmSecurityHeaders(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            app.UseHsts();

        return app.UseMiddleware<SecurityHeadersMiddleware>();
    }
}

// Sección Hsts de la configuración. Los valores por defecto son los de un despliegue nuevo.
public sealed class HstsSettings
{
    public int MaxAgeDays { get; set; } = 1;
    public bool IncludeSubDomains { get; set; }
}
