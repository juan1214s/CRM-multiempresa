using Microsoft.Extensions.Configuration;

namespace Crm.Infrastructure;

// Sección Aws de la configuración (normalmente por variables de entorno Aws__* en Lambda).
// En local queda vacía y no se registra ni se llama a ningún servicio de AWS.
public sealed class AwsConfigurationOptions
{
    public const string SectionName = "Aws";

    // Versión económica: prefijo en Parameter Store (ej. "/crm/eco").
    public string? ParameterStorePrefix { get; set; }

    // Versión staging/prod: secretos en Secrets Manager. Cada Lambda solo recibe los que necesita.
    public string? DbSecretId { get; set; }
    // Reemplaza el host del secreto de RDS por el endpoint de RDS Proxy cuando está configurado.
    public string? DbHostOverride { get; set; }
    public string? OriginVerifySecretId { get; set; }
    public string? AdminKeySecretId { get; set; }

    internal bool HasSecretsManagerSecrets =>
        !string.IsNullOrWhiteSpace(DbSecretId)
        || !string.IsNullOrWhiteSpace(OriginVerifySecretId)
        || !string.IsNullOrWhiteSpace(AdminKeySecretId);
}

public static class AwsConfigurationExtensions
{
    // Lee Aws:* de las fuentes ya cargadas (variables de entorno, appsettings) y añade
    // Parameter Store y/o Secrets Manager solo si están configurados.
    public static IConfigurationBuilder AddAwsConfiguration(this IConfigurationBuilder builder)
    {
        var options = builder.Build()
            .GetSection(AwsConfigurationOptions.SectionName)
            .Get<AwsConfigurationOptions>() ?? new AwsConfigurationOptions();

        if (!string.IsNullOrWhiteSpace(options.ParameterStorePrefix))
        {
            var prefix = options.ParameterStorePrefix.Trim();
            builder.AddSystemsManager(source =>
            {
                source.Path = prefix;
                source.Optional = false;
            });
        }

        if (options.HasSecretsManagerSecrets)
            builder.Add(new AwsSecretsConfigurationSource(options));

        return builder;
    }
}
