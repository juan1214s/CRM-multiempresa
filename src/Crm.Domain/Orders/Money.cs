namespace Crm.Domain;

// Siempre decimal y nunca double: 0.1 + 0.2 en double da 0.30000000000000004,
// y en dinero un centavo de diferencia hace que los totales no cuadren.
public static class Money
{
    // AwayFromZero es el redondeo que se aprende en la escuela (2.345 -> 2.35).
    // El de .NET por defecto es el bancario (2.345 -> 2.34), que sorprende en una factura.
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static decimal NonNegative(decimal amount, string field)
    {
        var rounded = Round(amount);
        return rounded >= 0 ? rounded : throw new DomainException($"El campo {field} no puede ser negativo.");
    }
}
