using Crm.Application;
using Crm.Domain;

namespace Crm.Api;

// Permisos declarados en cada ruta (.RequireUserSession(), .RequireAdmin()) en lugar de un if
// dentro de cada handler. El middleware ya resolvió quién llama; esto solo decide si puede.
public static class EndpointAccessFilters
{
    // Para rutas que gestionan accesos o la propia cuenta del usuario: una API key no puede
    // crear otras keys ni invitar usuarios, así una key filtrada no sirve para quedarse dentro.
    public static TBuilder RequireUserSession<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>().UserId is null
                ? ApiProblem.Result(StatusCodes.Status403Forbidden, "Esta ruta requiere iniciar sesión: no se puede usar con una API key.")
                : await next(context));

    public static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var user = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
            if (user.UserId is null)
                return ApiProblem.Result(StatusCodes.Status403Forbidden, "Esta ruta requiere iniciar sesión: no se puede usar con una API key.");
            if (user.Role != UserRole.Admin)
                return ApiProblem.Result(StatusCodes.Status403Forbidden, "Solo un administrador de la empresa puede hacer esto.");
            return await next(context);
        });
}
