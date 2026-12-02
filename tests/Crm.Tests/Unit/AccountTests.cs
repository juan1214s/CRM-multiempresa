using Crm.Domain;

namespace Crm.Tests;

public class AccountTests
{
    [Fact]
    public void Create_TrimsNameAndDefaultsCurrencyToUsd()
    {
        var account = Account.Create("  Tienda Aurora  ");

        Assert.Equal("Tienda Aurora", account.Name);
        Assert.Equal("USD", account.Currency);
        Assert.Equal(TimeSpan.Zero, account.CreatedAt.Offset);
    }

    [Fact]
    public void Create_NormalizesCurrencyToUppercase()
    {
        Assert.Equal("COP", Account.Create("Aurora", " cop ").Currency);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_RejectsEmptyName(string? name)
    {
        Assert.Throws<DomainException>(() => Account.Create(name!));
    }

    [Fact]
    public void Create_AcceptsNameAtMaxLengthAndRejectsLonger()
    {
        Account.Create(new string('a', Account.NameMaxLength));
        Assert.Throws<DomainException>(() => Account.Create(new string('a', Account.NameMaxLength + 1)));
    }

    [Theory]
    [InlineData("US")]
    [InlineData("USDT")]
    [InlineData("U5D")]
    [InlineData("ÑAN")]
    public void Create_RejectsInvalidCurrency(string currency)
    {
        Assert.Throws<DomainException>(() => Account.Create("Aurora", currency));
    }
}
