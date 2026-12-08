using System.Linq.Expressions;

namespace Crm.Domain;

// Rango [from, to): from incluido y to excluido. Así "del 1 al 8" y "del 8 al 15" no cuentan
// dos veces lo que pasó justo el 8 a las 00:00, y el front pide un día entero con [día, día + 1).
// Lo usan los filtros por fecha de órdenes y de clientes.
public sealed class DateRange
{
    private DateRange(DateTimeOffset? from, DateTimeOffset? to)
    {
        From = from;
        To = to;
    }

    public DateTimeOffset? From { get; }
    public DateTimeOffset? To { get; }

    // field es el prefijo del parámetro (placed, createdAt…): el mensaje nombra lo que escribió quien llama.
    public static DateRange Create(DateTimeOffset? from, DateTimeOffset? to, string field)
    {
        if (from is null && to is null)
            throw new DomainException($"Indica {field}From, {field}To o ambos.");
        if (from is not null && to is not null && from >= to)
            throw new DomainException($"{field}From debe ser anterior a {field}To.");

        // En UTC: Npgsql solo escribe timestamptz con offset 0, y las fechas se guardan en UTC.
        return new DateRange(from?.ToUniversalTime(), to?.ToUniversalTime());
    }

    // Una sola expresión con los dos extremos opcionales: el que falta no se agrega al árbol
    // (sin límite). Sirve para fechas que pueden ser null, como la última compra de un cliente
    // sin órdenes: una comparación con null es falsa y ese cliente no entra en el rango.
    public Expression<Func<T, bool>> Contains<T, TDate>(Expression<Func<T, TDate>> date)
    {
        var parameter = date.Parameters[0];
        Expression body = Expression.Constant(true);
        if (From is { } from)
            body = Expression.AndAlso(body, Expression.GreaterThanOrEqual(date.Body, Expression.Constant(from, typeof(TDate))));
        if (To is { } to)
            body = Expression.AndAlso(body, Expression.LessThan(date.Body, Expression.Constant(to, typeof(TDate))));
        return Expression.Lambda<Func<T, bool>>(body, parameter);
    }
}

public abstract class DateRangeSpecification<T>(DateTimeOffset? from, DateTimeOffset? to, string field) : Specification<T>
{
    protected DateRange Range { get; } = DateRange.Create(from, to, field);
}
