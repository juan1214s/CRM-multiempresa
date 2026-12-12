using System.Diagnostics.Metrics;

namespace Crm.Application;

// Métricas de negocio y seguridad del CRM, en el Meter "Crm". OpenTelemetry las exporta junto con
// las de ASP.NET Core (latencia, códigos de respuesta) y sobre ellas se ponen las alarmas.
// Las etiquetas son solo valores de un conjunto pequeño y fijo (resultado, motivo): nunca AccountId,
// email ni IP, porque cada valor distinto crea una serie nueva y el costo crece con cada empresa.
// El detalle por empresa está en los logs, con el mismo traceId.
public sealed class CrmMetrics
{
    public const string MeterName = "Crm";

    private readonly Counter<long> _logins;
    private readonly Counter<long> _authRejections;
    private readonly Counter<long> _webhookDeliveries;
    private readonly Counter<long> _rateLimited;

    public CrmMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _logins = meter.CreateCounter<long>(
            "crm.auth.logins", unit: "{login}",
            description: "Intentos de login por resultado: success, failed o locked.");
        _authRejections = meter.CreateCounter<long>(
            "crm.auth.rejections", unit: "{request}",
            description: "Peticiones a /api rechazadas por credenciales, por motivo.");
        _webhookDeliveries = meter.CreateCounter<long>(
            "crm.webhooks.deliveries", unit: "{delivery}",
            description: "Intentos de entrega de webhooks por resultado: delivered, retrying o exhausted.");
        _rateLimited = meter.CreateCounter<long>(
            "crm.ratelimit.rejections", unit: "{request}",
            description: "Peticiones rechazadas con 429 por superar el límite, por límite: apikey, session o anonymous_ip.");
    }

    public void LoginSucceeded() => _logins.Add(1, new KeyValuePair<string, object?>("result", "success"));

    public void LoginFailed() => _logins.Add(1, new KeyValuePair<string, object?>("result", "failed"));

    public void LoginLocked() => _logins.Add(1, new KeyValuePair<string, object?>("result", "locked"));

    // reason: missing_credentials, invalid_api_key, invalid_session, read_only_key, admin_key.
    public void AuthRejected(string reason) => _authRejections.Add(1, new KeyValuePair<string, object?>("reason", reason));

    // result: delivered, retrying (falló y se reintentará) o exhausted (agotó los reintentos).
    public void WebhookDelivery(string result) => _webhookDeliveries.Add(1, new KeyValuePair<string, object?>("result", result));

    // limit: apikey, session o anonymous_ip. Nunca la key ni la IP: el detalle está en el log RateLimited.
    public void RateLimited(string limit) => _rateLimited.Add(1, new KeyValuePair<string, object?>("limit", limit));
}
