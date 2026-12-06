using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class UserRepository(CrmDbContext db) : IUserRepository
{
    public void Add(User user) => db.Users.Add(user);

    public Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        db.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.Users.OrderBy(u => u.Email).ToListAsync(cancellationToken);

    public Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken = default) =>
        db.Users.CountAsync(u => u.Active && u.Role == UserRole.Admin, cancellationToken);

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default) =>
        db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email, cancellationToken);

    // Con la empresa: el login responde con sus datos y todavía no hay cuenta actual que filtrar.
    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        db.Users.IgnoreQueryFilters().Include(u => u.Account).FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

    public Task<User?> FindByInvitationTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        db.Users.IgnoreQueryFilters().Include(u => u.Account).FirstOrDefaultAsync(u => u.InvitationTokenHash == tokenHash, cancellationToken);

    public Task<User?> FindForSessionAsync(long id, CancellationToken cancellationToken = default) =>
        db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
}
