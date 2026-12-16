using System.Net;
using Crm.Application;
using Crm.Infrastructure;

namespace Crm.Tests;

public class WebhookEgressPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1", "loopback")]
    [InlineData("127.10.20.30", "loopback")]
    [InlineData("10.0.0.1", "red privada")]
    [InlineData("172.16.0.1", "red privada")]
    [InlineData("172.31.255.254", "red privada")]
    [InlineData("192.168.1.10", "red privada")]
    [InlineData("169.254.169.254", "link-local (metadata de la nube)")]
    [InlineData("100.64.0.1", "red compartida (CGNAT)")]
    [InlineData("0.0.0.0", "red no enrutable")]
    [InlineData("224.0.0.1", "multicast")]
    [InlineData("255.255.255.255", "reservada")]
    [InlineData("198.18.0.1", "reservada para pruebas de red")]
    [InlineData("::1", "loopback")]
    [InlineData("::", "dirección no especificada")]
    [InlineData("fe80::1", "link-local")]
    [InlineData("fd00:ec2::254", "red privada (incluida la metadata de AWS fd00:ec2::254)")]
    [InlineData("fc00::1", "red privada (incluida la metadata de AWS fd00:ec2::254)")]
    [InlineData("ff02::1", "multicast")]
    // IPv6 que esconden una IPv4 interna: se decide por la IPv4.
    [InlineData("::ffff:127.0.0.1", "loopback")]
    [InlineData("::ffff:169.254.169.254", "link-local (metadata de la nube)")]
    [InlineData("64:ff9b::a00:1", "red privada")]
    [InlineData("2002:c0a8:0101::1", "red privada")]
    public void InternalAddresses_AreBlocked(string ip, string reason) =>
        Assert.Equal(reason, WebhookEgressPolicy.WhyBlocked(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("52.95.110.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("64:ff9b::808:808")]
    public void PublicAddresses_AreAllowed(string ip) =>
        Assert.Null(WebhookEgressPolicy.WhyBlocked(IPAddress.Parse(ip)));

    [Fact]
    public void Http_IsBlockedByDefault()
    {
        var ex = Assert.Throws<WebhookDestinationBlockedException>(() =>
            WebhookEgressPolicy.Default.EnsureSchemeAllowed(new Uri("http://tienda.ejemplo.com/hooks")));

        Assert.Equal("tienda.ejemplo.com", ex.Host);
    }

    [Fact]
    public void Handler_DoesNotFollowRedirectsNorUseAProxy()
    {
        using var handler = WebhookEgressPolicy.Default.CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
    }
}
