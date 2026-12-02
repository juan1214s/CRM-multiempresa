using Crm.Domain;

namespace Crm.Tests;

public class CustomerFollowUpTests
{
    private static Customer NewCustomer(long accountId = 1)
    {
        var customer = Customer.Create(accountId, "ana@correo.com", "Ana", null, null);
        customer.ClearDomainEvents();
        return customer;
    }

    [Fact]
    public void BlockTwice_RecordsSingleEvent()
    {
        var customer = NewCustomer();

        customer.Block();
        customer.Block();

        Assert.Equal(CustomerStatus.Blocked, customer.Status);
        Assert.Equal("customer.blocked", Assert.Single(customer.DomainEvents).Type);
    }

    [Fact]
    public void UnblockActiveCustomer_DoesNothing()
    {
        var customer = NewCustomer();

        customer.Unblock();

        Assert.Empty(customer.DomainEvents);
    }

    [Fact]
    public void BlockThenUnblock_RecordsBothEvents()
    {
        var customer = NewCustomer();

        customer.Block();
        customer.Unblock();

        Assert.Equal(CustomerStatus.Active, customer.Status);
        Assert.Equal(["customer.blocked", "customer.unblocked"], customer.DomainEvents.Select(e => e.Type));
    }

    [Fact]
    public void AddTag_IsIdempotent()
    {
        var customer = NewCustomer();

        Assert.True(customer.AddTag(Tag.Create(1, "VIP")));
        Assert.False(customer.AddTag(Tag.Create(1, "vip")));

        Assert.Single(customer.Tags);
        Assert.Equal("customer.tag_added", Assert.Single(customer.DomainEvents).Type);
    }

    [Fact]
    public void AddTag_FromOtherAccount_IsRejected()
    {
        var customer = NewCustomer(accountId: 1);

        Assert.Throws<DomainException>(() => customer.AddTag(Tag.Create(2, "vip")));
    }

    [Fact]
    public void RemoveTag_RemovesOnlyWhenPresent()
    {
        var customer = NewCustomer();
        customer.AddTag(Tag.Create(1, "vip"));
        customer.ClearDomainEvents();

        Assert.False(customer.RemoveTag("mayorista"));
        Assert.True(customer.RemoveTag("VIP"));

        Assert.Empty(customer.Tags);
        Assert.Equal("customer.tag_removed", Assert.Single(customer.DomainEvents).Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Tag_RejectsEmptyName(string name)
    {
        Assert.Throws<DomainException>(() => Tag.Create(1, name));
    }

    [Fact]
    public void Tag_RejectsNameLongerThan60()
    {
        Tag.Create(1, new string('a', 60));
        Assert.Throws<DomainException>(() => Tag.Create(1, new string('a', 61)));
    }

    [Fact]
    public void AddNote_ValidatesBodyAndRaisesEvent()
    {
        var customer = NewCustomer();

        customer.AddNote("  Pidió factura  ", "laura");

        Assert.Equal("Pidió factura", Assert.Single(customer.Notes).Body);
        Assert.Equal("customer.note_added", Assert.Single(customer.DomainEvents).Type);
        Assert.Throws<DomainException>(() => customer.AddNote("", null));
        Assert.Throws<DomainException>(() => customer.AddNote(new string('a', 5001), null));
    }
}
