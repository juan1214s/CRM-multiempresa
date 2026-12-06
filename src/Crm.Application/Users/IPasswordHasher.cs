namespace Crm.Application;

// Distinto de IApiKeyHasher a propósito: una contraseña la elige una persona y puede estar en un
// diccionario, así que necesita un hash lento y con sal. Una API key es azar puro y se resume con SHA-256.
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string passwordHash, string password);
}
