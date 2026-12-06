namespace Crm.Domain;

public enum UserRole
{
    // Usa el CRM y además gestiona usuarios y API keys de su empresa.
    Admin,
    // Usa el CRM (clientes, tareas, órdenes…), pero no gestiona accesos.
    Member
}
