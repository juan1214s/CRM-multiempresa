using System.Net;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

// Logs de seguridad, auditoría y webhooks de la capa Application, con [LoggerMessage]: cada parámetro
// queda como campo propio en el JSON (State.Email, State.AccountId...) y por eso todos aparecen en el mensaje
// (el generador descarta los que no están en el texto). Los EventId son estables: las alarmas filtran por id.
// Rangos: 2xxx seguridad, 3xxx auditoría, 4xxx webhooks (ver docs/observabilidad.md).
// Nunca se registran contraseñas, keys, tokens, secretos de webhook ni el cuerpo de un webhook.
internal static partial class AppLog
{
    // ---------- Seguridad ----------

    [LoggerMessage(EventId = 2100, EventName = "LoginSucceeded", Level = LogLevel.Information,
        Message = "Login correcto de {Email} (usuario {UserId}, cuenta {AccountId}, ip {ClientIp})")]
    public static partial void LoginSucceeded(ILogger logger, string email, long userId, long accountId, IPAddress? clientIp);

    // Reason dice la causa real (unknown_email, wrong_password, inactive, invitation_pending): el cliente
    // recibe el mismo 401 para todas, pero quien investiga necesita distinguirlas.
    [LoggerMessage(EventId = 2101, EventName = "LoginFailed", Level = LogLevel.Warning,
        Message = "Login fallido de {Email}: {Reason} (ip {ClientIp})")]
    public static partial void LoginFailed(ILogger logger, string email, string reason, IPAddress? clientIp);

    [LoggerMessage(EventId = 2102, EventName = "LoginLocked", Level = LogLevel.Warning,
        Message = "Login bloqueado para {Email} hasta {LockedUntil} (ip {ClientIp})")]
    public static partial void LoginLocked(ILogger logger, string email, DateTimeOffset lockedUntil, IPAddress? clientIp);

    [LoggerMessage(EventId = 2103, EventName = "InvitationAccepted", Level = LogLevel.Information,
        Message = "Invitación aceptada por {Email} (usuario {UserId}, cuenta {AccountId}, ip {ClientIp})")]
    public static partial void InvitationAccepted(ILogger logger, string email, long userId, long accountId, IPAddress? clientIp);

    [LoggerMessage(EventId = 2104, EventName = "InvitationRejected", Level = LogLevel.Warning,
        Message = "Token de invitación inválido o vencido (ip {ClientIp})")]
    public static partial void InvitationRejected(ILogger logger, IPAddress? clientIp);

    [LoggerMessage(EventId = 2105, EventName = "PasswordChanged", Level = LogLevel.Information,
        Message = "Contraseña cambiada por {Email} (usuario {UserId}, cuenta {AccountId})")]
    public static partial void PasswordChanged(ILogger logger, string email, long userId, long accountId);

    [LoggerMessage(EventId = 2106, EventName = "PasswordChangeRejected", Level = LogLevel.Warning,
        Message = "Cambio de contraseña rechazado para {Email}: la contraseña actual no coincide (usuario {UserId}, cuenta {AccountId})")]
    public static partial void PasswordChangeRejected(ILogger logger, string email, long userId, long accountId);

    // ---------- Auditoría: quién cambió accesos o configuración ----------

    [LoggerMessage(EventId = 3000, EventName = "AccountCreated", Level = LogLevel.Information,
        Message = "Empresa {AccountId} ({AccountName}) creada con el administrador {OwnerEmail}")]
    public static partial void AccountCreated(ILogger logger, long accountId, string accountName, string ownerEmail);

    [LoggerMessage(EventId = 3001, EventName = "ApiKeyCreated", Level = LogLevel.Information,
        Message = "API key {ApiKeyId} ({ApiKeyName}, prefijo {ApiKeyPrefix}, solo lectura {ReadOnly}) creada por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void ApiKeyCreated(
        ILogger logger, long apiKeyId, string apiKeyName, string apiKeyPrefix, bool readOnly, long? actorUserId, long accountId);

    [LoggerMessage(EventId = 3002, EventName = "ApiKeyRevoked", Level = LogLevel.Information,
        Message = "API key {ApiKeyId} ({ApiKeyName}, prefijo {ApiKeyPrefix}) revocada por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void ApiKeyRevoked(ILogger logger, long apiKeyId, string apiKeyName, string apiKeyPrefix, long? actorUserId, long accountId);

    [LoggerMessage(EventId = 3003, EventName = "UserInvited", Level = LogLevel.Information,
        Message = "{Email} invitado como {Role} (usuario {TargetUserId}) por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void UserInvited(ILogger logger, string email, string role, long targetUserId, long? actorUserId, long accountId);

    [LoggerMessage(EventId = 3004, EventName = "UserUpdated", Level = LogLevel.Information,
        Message = "Usuario {TargetUserId} ({Email}) cambió de {OldRole}/activo {OldActive} a {Role}/activo {Active} por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void UserUpdated(
        ILogger logger, long targetUserId, string email, string oldRole, bool oldActive, string role, bool active, long? actorUserId, long accountId);

    [LoggerMessage(EventId = 3005, EventName = "InvitationReissued", Level = LogLevel.Information,
        Message = "Invitación renovada para {Email} (usuario {TargetUserId}) por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void InvitationReissued(ILogger logger, string email, long targetUserId, long? actorUserId, long accountId);

    // Solo el host del destino: la URL completa puede llevar un token en la ruta o en la query.
    [LoggerMessage(EventId = 3006, EventName = "WebhookSubscriptionCreated", Level = LogLevel.Information,
        Message = "Suscripción de webhook {SubscriptionId} hacia {TargetHost} para {EventTypes} creada por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void WebhookSubscriptionCreated(
        ILogger logger, long subscriptionId, string targetHost, string eventTypes, long? actorUserId, long accountId);

    [LoggerMessage(EventId = 3007, EventName = "WebhookSubscriptionDeactivated", Level = LogLevel.Information,
        Message = "Suscripción de webhook {SubscriptionId} hacia {TargetHost} desactivada por el usuario {ActorUserId} en la cuenta {AccountId}")]
    public static partial void WebhookSubscriptionDeactivated(ILogger logger, long subscriptionId, string targetHost, long? actorUserId, long accountId);

    // ---------- Webhooks ----------

    [LoggerMessage(EventId = 4000, EventName = "WebhookDelivered", Level = LogLevel.Information,
        Message = "Webhook {DeliveryId} ({EventType}) entregado a {TargetHost} con {ResponseCode} en el intento {Attempt} (cuenta {AccountId})")]
    public static partial void WebhookDelivered(
        ILogger logger, long deliveryId, string eventType, string targetHost, int? responseCode, int attempt, long accountId);

    [LoggerMessage(EventId = 4001, EventName = "WebhookFailed", Level = LogLevel.Warning,
        Message = "Webhook {DeliveryId} ({EventType}) falló hacia {TargetHost} con {ResponseCode} en el intento {Attempt}; próximo intento {NextRetryAt} (cuenta {AccountId})")]
    public static partial void WebhookFailed(
        ILogger logger, long deliveryId, string eventType, string targetHost, int? responseCode, int attempt, DateTimeOffset? nextRetryAt, long accountId);

    // Agotó los reintentos: nadie va a volver a intentarlo, por eso es Error y merece una alarma.
    [LoggerMessage(EventId = 4002, EventName = "WebhookExhausted", Level = LogLevel.Error,
        Message = "Webhook {DeliveryId} ({EventType}) hacia {TargetHost} agotó sus {Attempt} intentos con {ResponseCode} (cuenta {AccountId})")]
    public static partial void WebhookExhausted(
        ILogger logger, long deliveryId, string eventType, string targetHost, int? responseCode, int attempt, long accountId);

    [LoggerMessage(EventId = 4003, EventName = "WebhookSenderError", Level = LogLevel.Warning,
        Message = "El envío del webhook {DeliveryId} ({EventType}) hacia {TargetHost} lanzó una excepción en el intento {Attempt} (cuenta {AccountId})")]
    public static partial void WebhookSenderError(
        ILogger logger, Exception exception, long deliveryId, string eventType, string targetHost, int attempt, long accountId);

    // Evento de seguridad: alguien suscribió una URL que apunta a la red interna o a la metadata de la nube
    // (SSRF). No se conectó. Solo el host, nunca la URL completa.
    [LoggerMessage(EventId = 4004, EventName = "WebhookDestinationBlocked", Level = LogLevel.Warning,
        Message = "Webhook {DeliveryId} ({EventType}) bloqueado: {TargetHost} no es un destino permitido ({Reason}) en el intento {Attempt} (cuenta {AccountId})")]
    public static partial void WebhookDestinationBlocked(
        ILogger logger, long deliveryId, string targetHost, string reason, string eventType, int attempt, long accountId);

    // Un aviso repetido (o una entrega que ya no existe) que se descarta sin enviar. Normal con una cola
    // que entrega al menos una vez; muchos seguidos indicarían reservas demasiado cortas.
    [LoggerMessage(EventId = 4005, EventName = "WebhookDeliverySkipped", Level = LogLevel.Information,
        Message = "Entrega de webhook {DeliveryId} descartada sin enviar: {Reason}")]
    public static partial void WebhookDeliverySkipped(ILogger logger, long deliveryId, string reason);

    // El host de una URL sin lanzar: una URL rara no debe tumbar el log ni el envío.
    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "(url inválida)";
}
