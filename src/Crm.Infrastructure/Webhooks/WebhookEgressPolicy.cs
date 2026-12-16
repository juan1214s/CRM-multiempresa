using System.Net;
using System.Net.Sockets;
using Crm.Application;

namespace Crm.Infrastructure;

// Protección contra SSRF: a qué destinos puede conectarse el envío de webhooks.
//
// La URL de una suscripción la escribe una empresa. Sin esta política, una URL como
// https://169.254.169.254/... o https://intranet.local/ haría que el CRM llamara desde dentro de la red a la
// metadata de la nube (credenciales temporales) o a servicios internos, y guardara su respuesta en la entrega.
//
// La comprobación va en el ConnectCallback del handler, no antes de enviar: se resuelve el DNS, se validan
// todas las IPs y se conecta a esas mismas IPs. Validar antes y conectar después dejaría un hueco: un DNS que
// responde una IP pública a la validación y una privada a la conexión (DNS rebinding).
public sealed class WebhookEgressPolicy
{
    public static readonly WebhookEgressPolicy Default = new(allowLoopbackAndHttp: false);

    private readonly bool _allowLoopbackAndHttp;

    private WebhookEgressPolicy(bool allowLoopbackAndHttp) => _allowLoopbackAndHttp = allowLoopbackAndHttp;

    // Solo para pruebas: el receptor de prueba escucha en 127.0.0.1 y sin TLS. Es internal a propósito: no hay
    // ninguna clave de configuración que lo active, así que en un despliegue el bloqueo no se puede apagar.
    internal static WebhookEgressPolicy ForLocalTests() => new(allowLoopbackAndHttp: true);

    // Rangos que nunca son un receptor legítimo en internet. IPv4 y su equivalente IPv6 donde aplica.
    private static readonly (IPNetwork Network, string Reason)[] BlockedNetworks =
    [
        (IPNetwork.Parse("0.0.0.0/8"), "red no enrutable"),
        (IPNetwork.Parse("10.0.0.0/8"), "red privada"),
        (IPNetwork.Parse("100.64.0.0/10"), "red compartida (CGNAT)"),
        (IPNetwork.Parse("127.0.0.0/8"), "loopback"),
        (IPNetwork.Parse("169.254.0.0/16"), "link-local (metadata de la nube)"),
        (IPNetwork.Parse("172.16.0.0/12"), "red privada"),
        (IPNetwork.Parse("192.0.0.0/24"), "reservada"),
        (IPNetwork.Parse("192.0.2.0/24"), "reservada para documentación"),
        (IPNetwork.Parse("192.88.99.0/24"), "reservada"),
        (IPNetwork.Parse("192.168.0.0/16"), "red privada"),
        (IPNetwork.Parse("198.18.0.0/15"), "reservada para pruebas de red"),
        (IPNetwork.Parse("198.51.100.0/24"), "reservada para documentación"),
        (IPNetwork.Parse("203.0.113.0/24"), "reservada para documentación"),
        (IPNetwork.Parse("224.0.0.0/4"), "multicast"),
        (IPNetwork.Parse("240.0.0.0/4"), "reservada"),
        (IPNetwork.Parse("::/128"), "dirección no especificada"),
        (IPNetwork.Parse("::1/128"), "loopback"),
        (IPNetwork.Parse("::/96"), "IPv4 compatible (obsoleta)"),
        (IPNetwork.Parse("100::/64"), "reservada"),
        (IPNetwork.Parse("2001::/32"), "Teredo"),
        (IPNetwork.Parse("2001:db8::/32"), "reservada para documentación"),
        (IPNetwork.Parse("fc00::/7"), "red privada (incluida la metadata de AWS fd00:ec2::254)"),
        (IPNetwork.Parse("fe80::/10"), "link-local"),
        (IPNetwork.Parse("fec0::/10"), "site-local (obsoleta)"),
        (IPNetwork.Parse("ff00::/8"), "multicast")
    ];

    // Rangos IPv6 que llevan una IPv4 dentro: se decide por la IPv4 que esconden.
    private static readonly IPNetwork Nat64 = IPNetwork.Parse("64:ff9b::/96");
    private static readonly IPNetwork SixToFour = IPNetwork.Parse("2002::/16");

    // Por qué una IP no se permite, o null si es un destino público válido.
    public static string? WhyBlocked(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            if (Nat64.Contains(address))
                return WhyBlocked(new IPAddress(bytes[12..16]));
            if (SixToFour.Contains(address))
                return WhyBlocked(new IPAddress(bytes[2..6]));
        }

        foreach (var (network, reason) in BlockedNetworks)
            if (network.BaseAddress.AddressFamily == address.AddressFamily && network.Contains(address))
                return reason;
        return null;
    }

    public void EnsureSchemeAllowed(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps || (_allowLoopbackAndHttp && uri.Scheme == Uri.UriSchemeHttp))
            return;
        throw new WebhookDestinationBlockedException(uri.Host, "solo se envía por https");
    }

    // El handler de los envíos: sin redirecciones (una redirección podría llevar a una IP interna después de
    // pasar la validación), sin proxy, sin cookies y con la conexión validada por esta política.
    public SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        // Las conexiones se renuevan: si el DNS de un receptor cambia, se vuelve a resolver y validar.
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = ConnectAsync
    };

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);
        if (addresses.Length == 0)
            throw new HttpRequestException($"El host {host} no resolvió a ninguna IP.");

        // Si una sola de las IPs está prohibida se rechaza el host entero: no se deja elegir a la suerte
        // entre una IP pública y una interna.
        foreach (var address in addresses)
        {
            var reason = WhyBlocked(address);
            if (reason is not null && !(_allowLoopbackAndHttp && IPAddress.IsLoopback(address)))
                throw new WebhookDestinationBlockedException(host, reason);
        }

        // Se conecta a las IPs ya validadas, no al nombre: no hay una segunda resolución que pueda cambiar.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
