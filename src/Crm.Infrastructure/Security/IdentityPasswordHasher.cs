using Microsoft.AspNetCore.Identity;
using IAppPasswordHasher = Crm.Application.IPasswordHasher;

namespace Crm.Infrastructure;

// Adapter sobre el PasswordHasher de ASP.NET Core Identity (PBKDF2-HMAC-SHA512 con sal aleatoria
// y 100.000 iteraciones), sin traer el resto de Identity. El hash guarda su propia versión,
// así que si Microsoft sube las iteraciones, los hashes viejos se siguen verificando.
public sealed class IdentityPasswordHasher : IAppPasswordHasher
{
    // PasswordHasher<T> no usa el usuario para nada; el tipo genérico solo existe por la interfaz de Identity.
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object NoUser = new();

    public string Hash(string password) => Hasher.HashPassword(NoUser, password);

    public bool Verify(string passwordHash, string password) =>
        Hasher.VerifyHashedPassword(NoUser, passwordHash, password) is
            PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
}
