namespace Crm.Application;

/// <summary>Una página de resultados.</summary>
/// <param name="Items">Elementos de esta página.</param>
/// <param name="Page">Número de página, empezando en 1.</param>
/// <param name="PageSize">Tamaño de página usado (máximo 100).</param>
/// <param name="Total">Total de elementos que cumplen el filtro, en todas las páginas.</param>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public readonly record struct Paging(int Page, int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    // Se corrige en vez de rechazar: un pageSize de 500 devuelve 100, no un error,
    // porque el límite protege a la base, no es un error de quien llama.
    public static Paging From(int? page, int? pageSize) => new(
        Math.Max(page ?? 1, 1),
        Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));

    public int Skip => (Page - 1) * PageSize;
}
