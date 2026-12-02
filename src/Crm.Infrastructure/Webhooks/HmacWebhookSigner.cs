using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Crm.Application;

namespace Crm.Infrastructure;

// Formato X-Webhook-Signature: t=<unix>,v1=<hex>, con HMAC-SHA256 sobre "{t}.{cuerpo}".
// Incluir t dentro de lo firmado impide reutilizar una firma vieja con otro timestamp,
// y la tolerancia de tiempo impide reenviar un aviso capturado días después (replay).
public sealed class HmacWebhookSigner : IWebhookSigner
{
    public string HeaderName => "X-Webhook-Signature";

    public string Sign(string secret, string body, DateTimeOffset timestamp)
    {
        var t = timestamp.ToUnixTimeSeconds();
        return $"t={t},v1={Convert.ToHexStringLower(Compute(secret, t, body))}";
    }

    public bool Verify(string secret, string body, string? signatureHeader, DateTimeOffset now, TimeSpan tolerance)
    {
        if (!TryParse(signatureHeader, out var t, out var provided))
            return false;
        if (Math.Abs(now.ToUnixTimeSeconds() - t) > tolerance.TotalSeconds)
            return false;

        // Tiempo constante: una comparación normal se detiene en el primer byte distinto,
        // y midiendo cuánto tarda se podría adivinar la firma byte a byte.
        return CryptographicOperations.FixedTimeEquals(Compute(secret, t, body), provided);
    }

    private static byte[] Compute(string secret, long t, string body) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{body}"));

    private static bool TryParse(string? header, out long t, out byte[] signature)
    {
        t = 0;
        signature = [];
        if (string.IsNullOrWhiteSpace(header))
            return false;

        string? tText = null, v1 = null;
        foreach (var part in header.Split(','))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length != 2)
                return false;
            switch (pieces[0].Trim())
            {
                case "t": tText = pieces[1].Trim(); break;
                case "v1": v1 = pieces[1].Trim(); break;
            }
        }

        if (tText is null || v1 is null || v1.Length != 64
            || !long.TryParse(tText, NumberStyles.None, CultureInfo.InvariantCulture, out t))
            return false;

        try
        {
            signature = Convert.FromHexString(v1);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
