using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Crm.Api;

// Declara las dos claves para que el botón "Authorize" de Swagger permita probar las rutas,
// y marca cada operación solo con la clave que exige: /health no debe mostrar candado.
internal sealed class SecuritySchemesTransformer : IOpenApiDocumentTransformer
{
    private const string ApiKeyScheme = "ApiKey";
    private const string AdminKeyScheme = "AdminKey";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ApiKeyScheme] = HeaderScheme(ApiKeyMiddleware.HeaderName, "API key de la empresa.");
        document.Components.SecuritySchemes[AdminKeyScheme] = HeaderScheme(AccountEndpoints.AdminHeaderName, "Clave de administración (Admin:Key).");

        foreach (var (path, item) in document.Paths)
        {
            var scheme = path.StartsWith("/api", StringComparison.Ordinal) ? ApiKeyScheme
                : path.StartsWith("/admin", StringComparison.Ordinal) ? AdminKeyScheme
                : null;
            if (scheme is null || item.Operations is null)
                continue;

            foreach (var operation in item.Operations.Values)
            {
                operation.Security ??= [];
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(scheme, document)] = []
                });
            }
        }

        return Task.CompletedTask;
    }

    private static OpenApiSecurityScheme HeaderScheme(string headerName, string description) => new()
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = headerName,
        Description = description
    };
}
