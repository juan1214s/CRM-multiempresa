using System.Net;

namespace Crm.Api;

// La IP de quien llama. Detrás de un balanceador, RemoteIpAddress es la del balanceador hasta que
// UseForwardedHeaders la reemplaza por la de X-Forwarded-For, y solo si el balanceador está en
// ForwardedHeaders:KnownProxies o KnownNetworks: si no, cualquiera podría inventarse la IP.
public static class ClientAddress
{
    public static IPAddress? Of(HttpContext context) => Normalize(context.Connection.RemoteIpAddress);

    public static string? Text(HttpContext context) => Of(context)?.ToString();

    // Una IPv4 que llega como IPv6 mapeada (::ffff:1.2.3.4) se trata como IPv4: es la misma
    // dirección y así una búsqueda por "1.2.3.4" la encuentra en los logs y en la base.
    private static IPAddress? Normalize(IPAddress? ip) => ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
}
