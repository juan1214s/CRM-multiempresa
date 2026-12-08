using System.Reflection;
using Crm.Domain;

namespace Crm.Tests;

// Las especificaciones de órdenes y de datos del cliente, evaluadas en memoria con IsSatisfiedBy.
// Que EF las traduzca a SQL lo comprueba OrderSearchTests contra Postgres.
public class OrderSpecificationTests
{
    private static readonly DateTimeOffset Placed = DateTimeOffset.Parse("2026-11-02T10:00:00Z");
    private static readonly Account Account = WithId(Account.Create("Aurora", "USD"), 5);
    private static readonly Customer Ana = Customer.Create(5, "ana@correo.com", "Ana", "Gómez", "+57 300-123-4567");
    private static readonly Order Paid = Order.Create(Account, Ana, "SHOP-7", OrderStatus.Paid, "USD",
        [new("SKU-1", "Producto", 10m, 1)], null, 0, 0, 0, 10m, "pay_7", Placed);

    [Fact]
    public void DateRange_IncludesFromAndExcludesTo()
    {
        Assert.True(new OrderPlacedBetweenSpecification(Placed, Placed.AddDays(1)).IsSatisfiedBy(Paid));
        Assert.False(new OrderPlacedBetweenSpecification(Placed.AddDays(-1), Placed).IsSatisfiedBy(Paid));
        Assert.True(new OrderPlacedBetweenSpecification(null, Placed.AddTicks(1)).IsSatisfiedBy(Paid));
        Assert.False(new OrderPlacedBetweenSpecification(Placed.AddTicks(1), null).IsSatisfiedBy(Paid));
    }

    [Fact]
    public void DateRange_ComparesTheInstantWhateverTheTimeZone()
    {
        var bogota = Placed.ToOffset(TimeSpan.FromHours(-5));

        Assert.True(new OrderPlacedBetweenSpecification(bogota, bogota.AddMinutes(1)).IsSatisfiedBy(Paid));
    }

    [Fact]
    public void DateRange_RejectsInvertedOrEmptyRanges()
    {
        Assert.Throws<DomainException>(() => new OrderPlacedBetweenSpecification(Placed, Placed));
        Assert.Throws<DomainException>(() => new OrderUpdatedBetweenSpecification(Placed.AddDays(1), Placed));
        Assert.Throws<DomainException>(() => new OrderUpdatedBetweenSpecification(null, null));
    }

    [Fact]
    public void StatusIn_MatchesAnyOfTheStatuses()
    {
        Assert.True(new OrderStatusInSpecification([OrderStatus.Paid]).IsSatisfiedBy(Paid));
        Assert.True(new OrderStatusInSpecification([OrderStatus.Pending, OrderStatus.Paid]).IsSatisfiedBy(Paid));
        Assert.False(new OrderStatusInSpecification([OrderStatus.Pending, OrderStatus.Cancelled]).IsSatisfiedBy(Paid));
        Assert.Throws<DomainException>(() => new OrderStatusInSpecification([]));
    }

    [Fact]
    public void ExternalIdAndPaymentReference_AreExactAndTrimmed()
    {
        Assert.True(new OrderExternalIdSpecification("  SHOP-7 ").IsSatisfiedBy(Paid));
        Assert.False(new OrderExternalIdSpecification("SHOP").IsSatisfiedBy(Paid));
        Assert.True(new OrderPaymentReferenceSpecification("pay_7").IsSatisfiedBy(Paid));
        Assert.Throws<DomainException>(() => new OrderExternalIdSpecification(new string('x', Order.ExternalIdMaxLength + 1)));
    }

    [Theory]
    [InlineData("300 123", true)]
    [InlineData("(300)123-45", true)]
    [InlineData("57300", true)]
    [InlineData("301", false)]
    public void Phone_ComparesOnlyDigits(string phone, bool expected)
    {
        Assert.Equal(expected, new CustomerPhoneSpecification(phone).IsSatisfiedBy(Ana));
    }

    [Fact]
    public void CustomerFields_ArePartialAndIgnoreCase()
    {
        Assert.True(new CustomerFirstNameSpecification("AN").IsSatisfiedBy(Ana));
        Assert.True(new CustomerLastNameSpecification("GÓMEZ").IsSatisfiedBy(Ana));
        Assert.True(new CustomerEmailSpecification("@Correo").IsSatisfiedBy(Ana));
        Assert.False(new CustomerLastNameSpecification("pérez").IsSatisfiedBy(Ana));
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("sin dígitos")]
    public void Phone_RejectsTextWithoutDigits(string phone)
    {
        Assert.Throws<DomainException>(() => new CustomerPhoneSpecification(phone));
    }

    [Fact]
    public void Text_LongerThanTheLimitIsRejectedWithTheParameterName()
    {
        var error = Assert.Throws<DomainException>(() => new CustomerLastNameSpecification(new string('x', 101), "q"));

        Assert.Contains("q", error.Message);
    }

    private static T WithId<T>(T entity, long id) where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(entity, id);
        return entity;
    }
}

// Piezas compartidas por los filtros de órdenes y de clientes.
public class SharedFilterTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-02T10:00:00Z");

    [Fact]
    public void DateRange_WorksWithNullableDates_AndLeavesNullOut()
    {
        var range = DateRange.Create(Now.AddDays(-1), null, "lastOrder");
        var inRange = range.Contains((DateTimeOffset? d) => d).Compile();

        Assert.True(inRange(Now));
        Assert.False(inRange(Now.AddDays(-2)));
        Assert.False(inRange(null));
    }

    [Fact]
    public void DateRange_MessageNamesTheParameter()
    {
        var error = Assert.Throws<DomainException>(() => DateRange.Create(Now, Now, "lastOrder"));

        Assert.Contains("lastOrderFrom", error.Message);
    }

    [Theory]
    [InlineData("42", 42L, false)]
    [InlineData(" 42 ", 42L, false)]
    [InlineData("ana@", null, true)]
    [InlineData("gómez", null, true)]
    [InlineData("99999999999999999999", null, true)]
    public void QuickSearch_SplitsIdFromText(string q, long? id, bool hasMatch)
    {
        var quick = CustomerQuickSearch.Parse(q);

        Assert.Equal(id, quick.CustomerId);
        Assert.Equal(hasMatch, quick.Match is not null);
    }

    [Fact]
    public void QuickSearch_WithAt_SearchesEmail_OtherwiseLastName()
    {
        var ana = Customer.Create(1, "ana@correo.com", "Ana", "Gómez", null);

        Assert.True(CustomerQuickSearch.Parse("@correo").Match!.IsSatisfiedBy(ana));
        Assert.True(CustomerQuickSearch.Parse("GÓMEZ").Match!.IsSatisfiedBy(ana));
        Assert.False(CustomerQuickSearch.Parse("ana").Match!.IsSatisfiedBy(ana));
    }

    [Fact]
    public void Consent_AndCreatedRange()
    {
        var ana = Customer.Create(1, "ana@correo.com", "Ana", "Gómez", null);

        Assert.True(new CustomerMarketingConsentSpecification(false).IsSatisfiedBy(ana));
        Assert.True(new CustomerCreatedBetweenSpecification(ana.CreatedAt, null).IsSatisfiedBy(ana));
        Assert.False(new CustomerCreatedBetweenSpecification(null, ana.CreatedAt).IsSatisfiedBy(ana));
    }
}
