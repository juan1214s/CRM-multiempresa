namespace Crm.Api;

// Cabeceras de seguridad en todas las respuestas de la API. Solo las que tienen efecto en una API JSON
// consumida por el dashboard desde el mismo dominio (ver docs/decisiones.md):
// - Cache-Control: no-store. Las respuestas traen datos personales de clientes: ni el navegador
//   (botón "atrás" en un equipo compartido) ni una caché intermedia (CloudFront, un proxy) deben guardarlas.
//   Una caché cuya clave no incluya la API key o la cookie podría entregar los datos de una empresa a otra.
// - X-Content-Type-Options: nosniff. El navegador respeta application/json y nunca interpreta como HTML
//   un texto que escribió un usuario (una nota con <script>). También refuerza el bloqueo de lecturas desde otros sitios.
// - Cross-Origin-Resource-Policy: same-origin. Otra web no puede cargar respuestas de la API como imagen o script.
// HSTS lo pone UseHsts (solo fuera de Desarrollo) y la cabecera Server se apaga en Kestrel (Program.cs).
// Las cabeceras de una página (CSP, frame-ancestors, Referrer-Policy) van en el front, en CloudFront.
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        // En OnStarting y no antes de next: el manejador de excepciones limpia los encabezados al armar
        // un 500, y así también llegan a esa respuesta. Se escriben justo antes de enviar los encabezados.
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpContext)state).Response.Headers;
            headers.CacheControl = "no-store";
            headers.XContentTypeOptions = "nosniff";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}
