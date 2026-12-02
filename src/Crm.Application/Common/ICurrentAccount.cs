namespace Crm.Application;

public interface ICurrentAccount
{
    // 0 significa "nadie se autenticó": el filtro global no devuelve ninguna fila.
    long AccountId { get; }
    bool IsAuthenticated { get; }
}
