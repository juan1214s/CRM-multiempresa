namespace Crm.Domain;

public enum OrderStatus
{
    Pending,
    Paid,
    Shipped,
    Delivered,
    Cancelled,
    Refunded
}

public static class OrderStatusRules
{
    // La máquina de estados en una tabla y no en ifs repartidos: se lee de un vistazo
    // y una prueba puede recorrerla entera. cancelled y refunded no tienen salida: son finales.
    private static readonly Dictionary<OrderStatus, OrderStatus[]> Allowed = new()
    {
        [OrderStatus.Pending] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Shipped, OrderStatus.Cancelled, OrderStatus.Refunded],
        [OrderStatus.Shipped] = [OrderStatus.Delivered, OrderStatus.Refunded],
        [OrderStatus.Delivered] = [OrderStatus.Refunded],
        [OrderStatus.Cancelled] = [],
        [OrderStatus.Refunded] = []
    };

    // Solo estas cuentan como dinero recibido: una orden pendiente aún no se cobró,
    // y una cancelada o reembolsada se devolvió.
    public static readonly OrderStatus[] CountsAsSpent = [OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Delivered];

    public static bool CanTransition(OrderStatus from, OrderStatus to) => Allowed[from].Contains(to);
}
