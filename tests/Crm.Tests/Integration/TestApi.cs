using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using Npgsql;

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

    public const string Password = "una clave de prueba larga";

    // Un cliente con cookies (CreateClient las guarda por defecto) y la sesión del primer admin abierta.
    public static async Task<(HttpClient Session, CreateAccountResponse Account)> NewAdminSessionAsync(
        this CrmApiFactory factory, string name = "Empresa con sesión")
    {
        var account = await factory.CreateClient().CreateAccountAsync(name);
        var session = await factory.AcceptInvitationAsync(account.OwnerInvitation.Token);
        return (session, account);
    }

    public static async Task<HttpClient> AcceptInvitationAsync(this CrmApiFactory factory, string token, string password = Password)
    {
        var session = factory.CreateClient();
        var response = await session.PostAsJsonAsync("/auth/accept-invitation", new AcceptInvitationRequest(token, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return session;
    }

    public static async Task<HttpClient> LoginAsync(this CrmApiFactory factory, string email, string password = Password)
    {
        var session = factory.CreateClient();
        var response = await session.PostAsJsonAsync("/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return session;
    }

    // Para preparar estados difíciles de alcanzar por la API (una invitación vencida, un bloqueo que ya pasó).
    // El SQL usa @id para el parámetro.
    public static Task ExecuteSqlAsync(this CrmApiFactory factory, string sql, long id) =>
        factory.RunAsync(sql, "id", id, c => c.ExecuteNonQueryAsync());

    public static async Task<T> ScalarAsync<T>(this CrmApiFactory factory, string sql, long id) =>
        (T)(await factory.RunAsync(sql, "id", id, c => c.ExecuteScalarAsync()))!;

    // Igual, para tablas que se buscan por email (login_attempts). El SQL usa @email.
    public static Task ExecuteSqlForEmailAsync(this CrmApiFactory factory, string sql, string email) =>
        factory.RunAsync(sql, "email", email, c => c.ExecuteNonQueryAsync());

    public static async Task<T> ScalarForEmailAsync<T>(this CrmApiFactory factory, string sql, string email) =>
        (T)(await factory.RunAsync(sql, "email", email, c => c.ExecuteScalarAsync()))!;

    private static async Task<TResult> RunAsync<TResult>(
        this CrmApiFactory factory, string sql, string name, object value, Func<NpgsqlCommand, Task<TResult>> run)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(name, value);
        return await run(command);
    }
}

internal sealed record ProblemBody(string Title, int Status);
