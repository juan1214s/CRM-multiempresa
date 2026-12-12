namespace Crm.Api;

public static class SecurityHeadersExtensions
{
    // Un año: es el mínimo que piden los navegadores para la lista de precarga y el valor habitual.
    public static readonly TimeSpan HstsMaxAge = TimeSpan.FromDays(365);

    // HSTS: una vez que el navegador la ve por HTTPS, durante un año no vuelve a intentar HTTP en este dominio
    // ni en sus subdominios, así que nadie en la red (un wifi público) puede rebajar la conexión.
    // Sin preload: entrar en la lista de precarga de los navegadores es casi irreversible y obliga a que todos
    // los subdominios tengan HTTPS para siempre; se decide al tener el dominio definitivo.
    // La cabecera Server ("Kestrel") se apaga: no aporta nada a quien llama y le dice qué servidor atacar.
    public static WebApplicationBuilder AddCrmSecurityHeaders(this WebApplicationBuilder builder)
    {
        builder.Services.AddHsts(o =>
        {
            o.MaxAge = HstsMaxAge;
            o.IncludeSubDomains = true;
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
