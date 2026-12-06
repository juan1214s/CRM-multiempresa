using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

internal static class TestApi
{
    public static async Task<CreateAccountResponse> CreateAccountAsync(this HttpClient client, string name, string? currency = null)
    {
        var response = await client.SendCreateAccountAsync(new CreateAccountRequest(name, currency, UniqueEmail("admin")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateAccountResponse>())!;
    }

    public static Task<HttpResponseMessage> SendCreateAccountAsync(
        this HttpClient client, CreateAccountRequest request, string adminKey = CrmApiFactory.AdminKey)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, "/admin/accounts") { Content = JsonContent.Create(request) };
        message.Headers.Add("X-Admin-Key", adminKey);
        return client.SendAsync(message);
    }

    // Un cliente HTTP por empresa: así una prueba con dos cuentas no puede mezclar keys por error.
    public static HttpClient ForAccount(this CrmApiFactory factory, string apiKey)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    public static async Task<HttpClient> NewAccountClientAsync(this CrmApiFactory factory, string name = "Empresa de prueba")
    {
        var account = await factory.CreateClient().CreateAccountAsync(name);
        return factory.ForAccount(account.ApiKey);
    }

    public static string UniqueEmail(string prefix = "cliente") => $"{prefix}-{Guid.NewGuid():N}@correo.com";
}

internal sealed record ProblemBody(string Title, int Status);
