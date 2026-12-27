using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HemoCluster.Infrastructure.Users;

public sealed class UserStore(HemoClusterDbContext db)
{
    public Task<User?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<User?> FindByNameAsync(string username, CancellationToken cancellationToken) =>
        db.Users.FromSql($"SELECT * FROM users WHERE lower(username) = lower({username})")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Creates the user, or replaces the password and role of an existing one and enables it again.</summary>
    public Task SetAsync(string username, string passwordHash, UserRole role, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO users (id, username, password_hash, role)
            VALUES ({Guid.CreateVersion7()}, {username}, {passwordHash}, {role.ToString().ToUpperInvariant()})
            ON CONFLICT (lower(username)) DO UPDATE
            SET password_hash = EXCLUDED.password_hash, role = EXCLUDED.role, disabled_at = NULL
            """,
            cancellationToken);

    /// <summary>Users are never deleted, because reviews and signatures refer to them.</summary>
    public async Task<bool> DisableAsync(string username, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"UPDATE users SET disabled_at = COALESCE(disabled_at, now()) WHERE lower(username) = lower({username})",
            cancellationToken) > 0;
}
