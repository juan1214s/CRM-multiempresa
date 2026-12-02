using System.Text.Json;

namespace Crm.Tests;

// El criterio de terminado pide que Swagger muestre todas las rutas con sus respuestas posibles
// y que "Authorize" permita probarlas. Estas pruebas lo comprueban sobre el documento OpenAPI,
// así una ruta nueva sin documentar rompe el build en vez de pasar desapercibida.
[Collection(IntegrationCollection.Name)]
public class OpenApiDocumentTests(CrmApiFactory factory)
{
    private async Task<JsonElement> DocumentAsync()
    {
        var json = await factory.CreateClient().GetStringAsync("/openapi/v1.json");
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static IEnumerable<(string Path, string Method, JsonElement Operation)> Operations(JsonElement document) =>
        document.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(op => (path.Name, op.Name, op.Value)));

    [Fact]
    public async Task Document_DeclaresBothApiKeySchemes()
    {
        var schemes = (await DocumentAsync()).GetProperty("components").GetProperty("securitySchemes");

        Assert.Equal("X-Api-Key", schemes.GetProperty("ApiKey").GetProperty("name").GetString());
        Assert.Equal("X-Admin-Key", schemes.GetProperty("AdminKey").GetProperty("name").GetString());
    }

    [Fact]
    public async Task EveryOperation_HasTagSummaryDescriptionAndOperationId()
    {
        foreach (var (path, method, operation) in Operations(await DocumentAsync()))
        {
            var where = $"{method.ToUpperInvariant()} {path}";
            Assert.True(operation.TryGetProperty("tags", out _), $"{where} no tiene tag");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()), $"{where} no tiene summary");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()), $"{where} no tiene description");
            Assert.True(operation.TryGetProperty("operationId", out _), $"{where} no tiene nombre");
        }
    }

    [Fact]
    public async Task EveryApiOperation_RequiresApiKeyAndDocuments401()
    {
        var apiOperations = Operations(await DocumentAsync()).Where(o => o.Path.StartsWith("/api/")).ToList();

        // 28 rutas: 1 de cuentas, 15 de clientes, 1 de etiquetas, 3 de tareas, 4 de órdenes y 4 de webhooks.
        // Si alguna deja de registrarse, el documento la pierde sin error; este número lo detecta.
        Assert.True(apiOperations.Count >= 28, $"Solo se encontraron {apiOperations.Count} operaciones en /api");
        foreach (var (path, method, operation) in apiOperations)
        {
            var where = $"{method.ToUpperInvariant()} {path}";
            var security = operation.GetProperty("security").EnumerateArray().Single();
            Assert.True(security.TryGetProperty("ApiKey", out _), $"{where} no exige ApiKey");
            Assert.True(operation.GetProperty("responses").TryGetProperty("401", out _), $"{where} no documenta 401");
        }
    }

    [Fact]
    public async Task RoutesWithIdInPath_Document404()
    {
        var withId = Operations(await DocumentAsync()).Where(o => o.Path.StartsWith("/api/") && o.Path.Contains("{id}"));

        foreach (var (path, method, operation) in withId)
            Assert.True(operation.GetProperty("responses").TryGetProperty("404", out _),
                $"{method.ToUpperInvariant()} {path} no documenta 404");
    }

    [Fact]
    public async Task Health_IsPublic()
    {
        var health = (await DocumentAsync()).GetProperty("paths").GetProperty("/health").GetProperty("get");

        Assert.False(health.TryGetProperty("security", out _));
    }
}
