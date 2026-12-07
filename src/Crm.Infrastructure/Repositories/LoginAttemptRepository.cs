using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

// SQL directo y no EF a propósito: leer la fila, decidir y guardar serían dos viajes, y entre
// ellos cien peticiones simultáneas leerían "0 intentos" y verificarían cien contraseñas.
// El INSERT ... ON CONFLICT bloquea la fila mientras la actualiza, así que cada petición
// recibe un número de intento distinto y como mucho LoginThrottle.MaxAttempts llegan a verificar.
internal sealed class LoginAttemptRepository(CrmDbContext db) : ILoginAttemptRepository
{
    public async Task<DateTimeOffset?> RegisterAttemptAsync(string email, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var lockUntil = now + LoginThrottle.LockoutDuration;
        var forgetBefore = now - LoginThrottle.ForgetAfter;

        // Por fila existente:
        // - bloqueada: no cambia nada (el bloqueo no se alarga);
        // - ya agotó sus intentos: este es el siguiente, así que bloquea y reinicia el contador;
        // - si no: suma uno y quita un bloqueo vencido.
        // La limpieza de filas viejas va en la misma sentencia y nunca toca la del email actual.
        var lockedUntil = await db.Database.SqlQuery<DateTimeOffset?>($"""
            WITH forgotten AS (
              DELETE FROM login_attempts WHERE updated_at < {forgetBefore} AND email <> {email}
            )
            INSERT INTO login_attempts AS a (email, attempt_count, locked_until, updated_at)
            VALUES ({email}, 1, NULL, {now})
            ON CONFLICT (email) DO UPDATE SET
              attempt_count = CASE
                WHEN a.locked_until > {now} THEN a.attempt_count
                WHEN a.attempt_count >= {LoginThrottle.MaxAttempts} THEN 0
                ELSE a.attempt_count + 1 END,
              locked_until = CASE
                WHEN a.locked_until > {now} THEN a.locked_until
                WHEN a.attempt_count >= {LoginThrottle.MaxAttempts} THEN {lockUntil}
                ELSE NULL END,
              updated_at = {now}
            RETURNING locked_until AS "Value"
            """).ToListAsync(cancellationToken);

        var value = lockedUntil.Single();
        return value > now ? value : null;
    }

    public Task ResetAsync(string email, CancellationToken cancellationToken = default) =>
        db.Database.ExecuteSqlAsync($"DELETE FROM login_attempts WHERE email = {email}", cancellationToken);
}
