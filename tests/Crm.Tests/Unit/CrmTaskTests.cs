using Crm.Domain;

namespace Crm.Tests;

public class CrmTaskTests
{
    private static readonly Customer Customer = Customer.Create(7, "ana@correo.com", "Ana", null, null);

    [Fact]
    public void Create_StartsOpenWithCustomerAccountAndUtcDueDate()
    {
        var task = CrmTask.Create(Customer, "  Llamar  ", new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.FromHours(-5)), "laura");

        Assert.Equal(7, task.AccountId);
        Assert.Equal("Llamar", task.Title);
        Assert.Equal(CrmTaskStatus.Open, task.Status);
        Assert.Equal(TimeSpan.Zero, task.DueAt!.Value.Offset);
        Assert.Equal(15, task.DueAt.Value.Hour);
        Assert.Equal("task.created", Assert.Single(task.DomainEvents).Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsEmptyTitle(string title)
    {
        Assert.Throws<DomainException>(() => CrmTask.Create(Customer, title, null, null));
    }

    [Fact]
    public void Create_RejectsTitleLongerThan300()
    {
        CrmTask.Create(Customer, new string('a', 300), null, null);
        Assert.Throws<DomainException>(() => CrmTask.Create(Customer, new string('a', 301), null, null));
    }

    [Fact]
    public void Complete_SetsDoneAndDate()
    {
        var task = CrmTask.Create(Customer, "Llamar", null, null);
        task.ClearDomainEvents();

        task.Complete();

        Assert.Equal(CrmTaskStatus.Done, task.Status);
        Assert.NotNull(task.CompletedAt);
        Assert.Equal("task.completed", Assert.Single(task.DomainEvents).Type);
    }

    [Fact]
    public void CompleteTwice_IsAnError()
    {
        var task = CrmTask.Create(Customer, "Llamar", null, null);
        task.Complete();

        Assert.Throws<DomainException>(() => task.Complete());
    }
}
