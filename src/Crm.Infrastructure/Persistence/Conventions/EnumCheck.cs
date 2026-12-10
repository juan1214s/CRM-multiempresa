namespace Crm.Infrastructure;

// CHECK "columna IN ('a', 'b')" a partir de los valores del enum, en minúsculas como los guarda
// LowercaseEnumConverter. Al agregar un valor al enum cambia el CHECK, y EF pide una migración nueva:
// la base nunca se queda rechazando un valor que el código ya usa.
internal static class EnumCheck
{
    public static string Sql<TEnum>(string column) where TEnum : struct, Enum =>
        $"{column} IN ({string.Join(", ", Enum.GetNames<TEnum>().Select(n => $"'{n.ToLowerInvariant()}'"))})";
}
