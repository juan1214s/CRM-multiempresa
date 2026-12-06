using System.Globalization;
using System.Security.Claims;
using Crm.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Crm.Api;

// La cookie solo lleva identificadores, cifrados con Data Protection. El rol y si el usuario
// sigue activo se leen de la base en cada petición: la cookie nunca es la fuente de verdad.
public static class SessionCookie
{
    public const string Name = "crm_session";
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private const string UserIdClaim = "uid";
    private const string AccountIdClaim = "aid";
    private const string VersionClaim = "sv";

    public static void Configure(CookieAuthenticationOptions options, IHostEnvironment environment)
    {
        options.Cookie.Name = Name;
        // HttpOnly: el JavaScript de la página no puede leerla, así un XSS no se la lleva.
        options.Cookie.HttpOnly = true;
        // Strict: el navegador no la envía en peticiones que nacen en otro sitio, lo que frena CSRF.
        // Funciona porque el dashboard y la API se sirven desde el mismo dominio.
        options.Cookie.SameSite = SameSiteMode.Strict;
        // En Desarrollo se acepta http para poder probar desde Swagger en http://localhost:5207.
        options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // Es una API: nada de redirigir a una página de login.
        options.Events.OnRedirectToLogin = context => SetStatus(context.Response, StatusCodes.Status401Unauthorized);
        options.Events.OnRedirectToAccessDenied = context => SetStatus(context.Response, StatusCodes.Status403Forbidden);
    }

    public static Task SignInAsync(HttpContext context, UserSession session)
    {
        Claim[] claims =
        [
            new(UserIdClaim, session.UserId.ToString(CultureInfo.InvariantCulture)),
            new(AccountIdClaim, session.AccountId.ToString(CultureInfo.InvariantCulture)),
            new(VersionClaim, session.SessionVersion.ToString(CultureInfo.InvariantCulture))
        ];
        return context.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)));
    }

    public static Task SignOutAsync(HttpContext context) => context.SignOutAsync(Scheme);

    public static bool TryRead(ClaimsPrincipal principal, out long userId, out long accountId, out int version)
    {
        userId = accountId = 0;
        version = 0;
        return principal.Identity?.IsAuthenticated == true
            && long.TryParse(principal.FindFirstValue(UserIdClaim), CultureInfo.InvariantCulture, out userId)
            && long.TryParse(principal.FindFirstValue(AccountIdClaim), CultureInfo.InvariantCulture, out accountId)
            && int.TryParse(principal.FindFirstValue(VersionClaim), CultureInfo.InvariantCulture, out version);
    }

    private static Task SetStatus(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
