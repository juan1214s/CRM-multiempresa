namespace Crm.Domain;

// Solo se alcanza a través de su Order. El nombre del producto es una foto del momento
// de la compra: si la tienda lo renombra mañana, la orden debe seguir diciendo lo que se vendió.
public sealed class OrderItem : Entity
{
    public const int SkuMaxLength = 64;
    public const int ProductNameMaxLength = 250;

    private OrderItem() { }

    public long OrderId { get; private set; }
    public string Sku { get; private set; } = null!;
    public string ProductName { get; private set; } = null!;
    public decimal UnitPrice { get; private set; }
    public int Quantity { get; private set; }
    public decimal LineTotal { get; private set; }

    internal static OrderItem Create(string sku, string productName, decimal unitPrice, int quantity)
    {
        if (quantity <= 0)
            throw new DomainException("La cantidad de cada ítem debe ser mayor que 0.");

        var price = Money.NonNegative(unitPrice, "unitPrice");
        return new OrderItem
        {
            Sku = Text.Required(sku, "sku", SkuMaxLength),
            ProductName = Text.Required(productName, "productName", ProductNameMaxLength),
            UnitPrice = price,
            Quantity = quantity,
            LineTotal = Money.Round(price * quantity)
        };
    }
}

public sealed record OrderItemData(string Sku, string ProductName, decimal UnitPrice, int Quantity);
