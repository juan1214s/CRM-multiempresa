namespace Crm.Application;

public sealed class ConflictException(string message, Exception? inner = null) : Exception(message, inner);
