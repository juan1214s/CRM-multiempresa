using Crm.Infrastructure;

namespace Crm.Tests;

public class HmacWebhookSignerTests
{
    private const string Secret = "whsec_prueba";
    private const string Body = """{"id":1,"type":"customer.created"}""";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);
    private readonly HmacWebhookSigner _signer = new();

    [Fact]
    public void Sign_ProducesTimestampAndHexSignature()
    {
        var header = _signer.Sign(Secret, Body, Now);

        Assert.Matches($"^t={Now.ToUnixTimeSeconds()},v1=[0-9a-f]{{64}}$", header);
    }

    [Fact]
    public void Verify_AcceptsValidSignature()
    {
        var header = _signer.Sign(Secret, Body, Now);

        Assert.True(_signer.Verify(Secret, Body, header, Now.AddSeconds(30), Tolerance));
    }

    [Fact]
    public void Verify_RejectsModifiedBody()
    {
        var header = _signer.Sign(Secret, Body, Now);

        Assert.False(_signer.Verify(Secret, Body.Replace("1", "2"), header, Now, Tolerance));
    }

    [Fact]
    public void Verify_RejectsWrongSecret()
    {
        var header = _signer.Sign(Secret, Body, Now);

        Assert.False(_signer.Verify("whsec_otro", Body, header, Now, Tolerance));
    }

    [Fact]
    public void Verify_RejectsSignatureOlderThanTolerance()
    {
        var header = _signer.Sign(Secret, Body, Now);

        Assert.False(_signer.Verify(Secret, Body, header, Now.AddMinutes(6), Tolerance));
    }

    [Fact]
    public void Verify_RejectsTimestampChangedByAttacker()
    {
        // Reusar la firma vieja con un t nuevo no sirve: t está dentro de lo firmado.
        var header = _signer.Sign(Secret, Body, Now);
        var forged = header.Replace($"t={Now.ToUnixTimeSeconds()}", $"t={Now.AddMinutes(10).ToUnixTimeSeconds()}");

        Assert.False(_signer.Verify(Secret, Body, forged, Now.AddMinutes(10), Tolerance));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("basura")]
    [InlineData("t=abc,v1=00")]
    [InlineData("t=1764590400")]
    [InlineData("v1=0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("t=1764590400,v1=zz00000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("t=1764590400,v1=abcd")]
    public void Verify_RejectsMalformedHeaders(string? header)
    {
        Assert.False(_signer.Verify(Secret, Body, header, Now, Tolerance));
    }
}
