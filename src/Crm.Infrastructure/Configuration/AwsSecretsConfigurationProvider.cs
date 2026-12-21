using System.Text.Json;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Crm.Infrastructure;

internal sealed class AwsSecretsConfigurationSource(
    AwsConfigurationOptions options,
    Func<string, string>? fetchSecret = null) : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) =>
        new AwsSecretsConfigurationProvider(options, fetchSecret);
}

// Carga al arrancar los secretos indicados en Aws:* desde AWS Secrets Manager y los expone
// con las claves estándar de la aplicación (ConnectionStrings:Crm, OriginVerify:Secret, Admin:Key).
internal sealed class AwsSecretsConfigurationProvider(
    AwsConfigurationOptions options,
    Func<string, string>? fetchSecret = null) : ConfigurationProvider
{
    public override void Load()
    {
        using var client = fetchSecret is null ? new AmazonSecretsManagerClient() : null;
        string Fetch(string secretId)
        {
            if (fetchSecret is not null)
                return fetchSecret(secretId);

            var response = client!.GetSecretValueAsync(new GetSecretValueRequest { SecretId = secretId })
                .GetAwaiter()
                .GetResult();
            if (string.IsNullOrWhiteSpace(response.SecretString))
                throw new InvalidOperationException($"El secreto '{secretId}' no contiene texto.");
            return response.SecretString;
        }

        if (!string.IsNullOrWhiteSpace(options.DbSecretId))
            Data["ConnectionStrings:Crm"] = BuildPostgresConnectionString(
                Fetch(options.DbSecretId.Trim()), options.DbHostOverride);

        if (!string.IsNullOrWhiteSpace(options.OriginVerifySecretId))
            Data["OriginVerify:Secret"] = ReadSingleSecret(
                Fetch(options.OriginVerifySecretId.Trim()), nameof(AwsConfigurationOptions.OriginVerifySecretId));

        if (!string.IsNullOrWhiteSpace(options.AdminKeySecretId))
            Data["Admin:Key"] = ReadSingleSecret(
                Fetch(options.AdminKeySecretId.Trim()), nameof(AwsConfigurationOptions.AdminKeySecretId));
    }

    internal static string BuildPostgresConnectionString(string rawJson, string? hostOverride)
    {
        using var doc = ParseObject(rawJson, nameof(AwsConfigurationOptions.DbSecretId));
        var root = doc.RootElement;

        var host = !string.IsNullOrWhiteSpace(hostOverride)
            ? hostOverride.Trim()
            : GetString(root, "host");
        var port = GetPort(root);
        var database = GetString(root, "dbname") ?? GetString(root, "database");
        var username = GetString(root, "username");
        var password = GetString(root, "password");

        if (string.IsNullOrWhiteSpace(host))
            throw new InvalidOperationException("El secreto de base de datos no contiene 'host'.");
        if (string.IsNullOrWhiteSpace(database))
            throw new InvalidOperationException("El secreto de base de datos no contiene 'dbname' ni 'database'.");
        if (string.IsNullOrWhiteSpace(username))
            throw new InvalidOperationException("El secreto de base de datos no contiene 'username'.");
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("El secreto de base de datos no contiene 'password'.");

        return new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Database = database,
            Username = username,
            Password = password,
            SslMode = SslMode.Require
        }.ConnectionString;
    }

    internal static string ReadSingleSecret(string raw, string fieldName)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException($"El secreto configurado en '{fieldName}' está vacío.");

        if (!trimmed.StartsWith('{'))
            return trimmed;

        using var doc = ParseObject(trimmed, fieldName);
        var value = GetString(doc.RootElement, "secret") ?? GetString(doc.RootElement, "value");
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"El secreto JSON de '{fieldName}' no contiene 'secret' ni 'value'.");
        return value.Trim();
    }

    private static JsonDocument ParseObject(string rawJson, string fieldName)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"El secreto de '{fieldName}' no tiene un JSON válido.", ex);
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            doc.Dispose();
            throw new InvalidOperationException($"El secreto de '{fieldName}' debe ser un objeto JSON.");
        }

        return doc;
    }

    private static string? GetString(JsonElement obj, string name)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }
        return null;
    }

    private static int GetPort(JsonElement obj)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (!string.Equals(property.Name, "port", StringComparison.OrdinalIgnoreCase))
                continue;

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var number))
                return number;

            if (property.Value.ValueKind == JsonValueKind.String
                && int.TryParse(property.Value.GetString(), out var parsed))
                return parsed;

            throw new InvalidOperationException("El campo 'port' del secreto de base de datos no es válido.");
        }
        return 5432;
    }
}
