using Crm.Domain;

namespace Crm.Application;

// Lo usan el alta de empresas (primer admin) y la gestión de usuarios: un solo lugar
// para el formato del token y la comprobación de email repetido.
internal static class Invitations
{
    public const string TokenPrefix = "inv_";

    public static (User User, GeneratedApiKey Token) Create(
        IApiKeyHasher hasher, Account account, string email, UserRole role, DateTimeOffset now)
    {
        var token = hasher.Generate(TokenPrefix);
        return (User.Invite(account, email, role, token.Hash, now), token);
    }

    public static async Task EnsureEmailIsFreeAsync(IUserRepository users, string email, CancellationToken cancellationToken)
    {
        if (await users.EmailExistsAsync(email, cancellationToken))
            throw new ConflictException("Ya existe un usuario con ese email.");
    }

    public static InvitationResponse ToResponse(User user, GeneratedApiKey token) =>
        new(user.Id, user.Email, token.PlainKey, user.InvitationExpiresAt!.Value);
}
