using Crm.Domain;

namespace Crm.Tests;

public class CustomerTests
{
    private static Customer NewCustomer(IReadOnlyDictionary<string, string>? tracking = null) =>
        Customer.Create(1, "ana@correo.com", "Ana", "Gómez", null, tracking);

    [Fact]
    public void Create_NormalizesEmailAndStartsActive()
    {
        var customer = Customer.Create(1, "  Ana.Gomez@Correo.COM ", "Ana", null, null);

        Assert.Equal("ana.gomez@correo.com", customer.Email);
        Assert.Equal(CustomerStatus.Active, customer.Status);
        Assert.Null(customer.DeletedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sin-arroba")]
    [InlineData("a@b")]
    [InlineData("con espacio@correo.com")]
    public void Create_RejectsInvalidEmail(string email)
    {
        Assert.Throws<DomainException>(() => Customer.Create(1, email, null, null, null));
    }

    [Fact]
    public void Create_RejectsEmailLongerThan320()
    {
        var email = new string('a', 310) + "@correo.com";
        Assert.Throws<DomainException>(() => Customer.Create(1, email, null, null, null));
    }

    [Fact]
    public void Create_RejectsNameLongerThan100AndPhoneLongerThan30()
    {
        Assert.Throws<DomainException>(() => Customer.Create(1, "a@b.co", new string('a', 101), null, null));
        Assert.Throws<DomainException>(() => Customer.Create(1, "a@b.co", null, null, new string('1', 31)));
    }

    [Fact]
    public void Tracking_Accepts20KeysAndRejects21()
    {
        var twenty = Enumerable.Range(1, 20).ToDictionary(i => $"tracking{i}", i => $"v{i}");
        Assert.Equal(20, NewCustomer(twenty).Tracking.Count);

        var twentyOne = Enumerable.Range(1, 21).ToDictionary(i => $"tracking{i}", i => $"v{i}");
        Assert.Throws<DomainException>(() => NewCustomer(twentyOne));
    }

    [Fact]
    public void Tracking_RejectsKeyOrValueTooLong()
    {
        Assert.Throws<DomainException>(() => NewCustomer(new Dictionary<string, string> { [new string('k', 51)] = "v" }));
        Assert.Throws<DomainException>(() => NewCustomer(new Dictionary<string, string> { ["k"] = new string('v', 501) }));
    }

    [Fact]
    public void Create_RaisesCustomerCreatedWithReadablePayload()
    {
        var customer = NewCustomer();

        var created = Assert.Single(customer.DomainEvents);
        Assert.Equal("customer.created", created.Type);
        Assert.Contains("ana@correo.com", System.Text.Json.JsonSerializer.Serialize(created.Payload));
    }

    [Fact]
    public void UpdateProfile_WithSameValues_RaisesNoEvent()
    {
        var customer = NewCustomer();
        customer.ClearDomainEvents();

        customer.UpdateProfile("Ana", "Gómez", null);
        Assert.Empty(customer.DomainEvents);

        customer.UpdateProfile("Ana María", "Gómez", null);
        Assert.Equal("customer.updated", Assert.Single(customer.DomainEvents).Type);
    }

    [Fact]
    public void AddAddress_KeepsOnlyOneDefaultPerType()
    {
        var customer = NewCustomer();

        var first = customer.AddAddress(AddressType.Shipping, "Calle 1", null, "Medellín", null, null, "co", isDefault: true);
        var billing = customer.AddAddress(AddressType.Billing, "Calle 2", null, "Medellín", null, null, "CO", isDefault: true);
        var second = customer.AddAddress(AddressType.Shipping, "Calle 3", null, "Bogotá", null, null, "CO", isDefault: true);

        Assert.False(first.IsDefault);
        Assert.True(second.IsDefault);
        Assert.True(billing.IsDefault);
        Assert.Equal("CO", first.Country);
    }

    [Theory]
    [InlineData("COL")]
    [InlineData("C")]
    [InlineData("1A")]
    public void AddAddress_RejectsInvalidCountry(string country)
    {
        Assert.Throws<DomainException>(() =>
            NewCustomer().AddAddress(AddressType.Shipping, "Calle 1", null, "Medellín", null, null, country, false));
    }

    [Fact]
    public void Delete_IsLogicalAndIdempotent()
    {
        var customer = NewCustomer();
        customer.ClearDomainEvents();

        customer.Delete();
        var deletedAt = customer.DeletedAt;
        customer.Delete();

        Assert.NotNull(deletedAt);
        Assert.Equal(deletedAt, customer.DeletedAt);
        Assert.Equal("customer.deleted", Assert.Single(customer.DomainEvents).Type);
    }
}
