using Crm.Domain;

namespace Crm.Tests;

public class SpecificationTests
{
    private static readonly Customer Ana = Customer.Create(1, "ana.gomez@correo.com", "Ana", "Gómez", null);
    private static readonly Customer Luis = Customer.Create(1, "luis@empresa.com", "Luis", "Pérez", null);

    [Theory]
    [InlineData("ANA", true)]
    [InlineData("gómez", true)]
    [InlineData("correo.com", true)]
    [InlineData("pérez", false)]
    public void Text_SearchesEmailFirstAndLastNameIgnoringCase(string text, bool expected)
    {
        Assert.Equal(expected, new CustomerTextSpecification(text).IsSatisfiedBy(Ana));
    }

    [Fact]
    public void Text_RejectsEmptySearch()
    {
        Assert.Throws<DomainException>(() => new CustomerTextSpecification("  "));
    }

    [Fact]
    public void Status_MatchesOnlyThatStatus()
    {
        Assert.True(new CustomerStatusSpecification(CustomerStatus.Active).IsSatisfiedBy(Ana));
        Assert.False(new CustomerStatusSpecification(CustomerStatus.Blocked).IsSatisfiedBy(Ana));
    }

    [Fact]
    public void And_RequiresBothConditions()
    {
        var spec = new CustomerTextSpecification("correo")
            .And(new CustomerStatusSpecification(CustomerStatus.Active));
        var impossible = new CustomerTextSpecification("correo")
            .And(new CustomerStatusSpecification(CustomerStatus.Blocked));

        Assert.True(spec.IsSatisfiedBy(Ana));
        Assert.False(spec.IsSatisfiedBy(Luis));
        Assert.False(impossible.IsSatisfiedBy(Ana));
    }

    [Fact]
    public void And_ChainsMoreThanTwoSpecifications()
    {
        var spec = new CustomerTextSpecification("ana")
            .And(new CustomerTextSpecification("gómez"))
            .And(new CustomerStatusSpecification(CustomerStatus.Active));

        Assert.True(spec.IsSatisfiedBy(Ana));
        Assert.False(spec.IsSatisfiedBy(Luis));
    }

    [Fact]
    public void All_DoesNotFilterAnything()
    {
        Assert.True(Specification<Customer>.All.IsSatisfiedBy(Ana));
        Assert.True(Specification<Customer>.All.IsSatisfiedBy(Luis));
    }

    [Fact]
    public void AndWithAll_ReturnsTheOtherSpecification()
    {
        var text = new CustomerTextSpecification("ana");

        Assert.Same(text, Specification<Customer>.All.And(text));
        Assert.Same(text, text.And(Specification<Customer>.All));
    }
}
