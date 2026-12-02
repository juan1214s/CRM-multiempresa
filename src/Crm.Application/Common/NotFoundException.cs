namespace Crm.Application;

public sealed class NotFoundException(string message) : Exception(message);
