using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Crm.Api;

// Todo /api tiene el límite global por API key o sesión (RateLimitingExtensions), así que todas sus
// operaciones pueden responder 429. Se agrega aquí y no con .ProducesProblem(429) en cada endpoint:
// una ruta nueva queda documentada sin que nadie se acuerde, igual que queda limitada.
// Las rutas anónimas con límite por IP ya declaran su 429 en el endpoint.
internal sealed class RateLimitResponsesTransformer : IOpenApiDocumentTransformer
{
    private const string TooManyRequests = "429";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var (path, item) in document.Paths)
        {
            if (!path.StartsWith("/api", StringComparison.Ordinal) || item.Operations is null)
                continue;

            foreach (var operation in item.Operations.Values)
            {
                operation.Responses ??= new OpenApiResponses();
                if (operation.Responses.ContainsKey(TooManyRequests))
                    continue;

                // El cuerpo es el mismo { title, status, traceId } que el 401 que ya declara la operación.
                var problem = operation.Responses.TryGetValue("401", out var unauthorized) ? unauthorized.Content : null;
                operation.Responses[TooManyRequests] = new OpenApiResponse
                {
                    Description = "Se superó el límite de peticiones de la API key o de la sesión. " +
                                  "El encabezado Retry-After indica en cuántos segundos se puede reintentar.",
                    Content = problem is null ? null : new Dictionary<string, OpenApiMediaType>(problem.ToDictionary(p => p.Key, p => (OpenApiMediaType)p.Value))
                };
            }
        }

        return Task.CompletedTask;
    }
}
