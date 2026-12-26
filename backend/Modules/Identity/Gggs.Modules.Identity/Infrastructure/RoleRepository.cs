using Gggs.Data;
using Gggs.Modules.Identity.Application.Users;
using Gggs.Modules.Identity.Domain.Roles;
using Gggs.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Identity.Infrastructure;

/// <summary>Role and grant persistence.</summary>
public sealed class RoleRepository(AppDbContext dbContext, TimeProvider timeProvider) : IRoleRepository
{
    public async Task<Role?> GetAsync(Guid roleId, CancellationToken cancellationToken = default)
        => await dbContext.Roles.FirstOrDefaultAsync(role => role.Id == roleId, cancellationToken);

    public async Task<IReadOnlyList<UserRole>> GetGrantsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
        => await dbContext.UserRoles
            .Where(grant => grant.UserId == userId)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Everyone who currently holds a permission, through any role and any active grant.
    /// <para>
    /// Deliberately evaluated in memory rather than in SQL. Role permissions are stored as JSON,
    /// so the alternative is a JSON query that would need an index nobody would remember to add -
    /// and this runs only when disabling a user or clearing their roles, where a handful of roles
    /// is being scanned, not a table of them.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<Guid>> GetUserIdsWithPermissionAsync(
        string permissionCode,
        CancellationToken cancellationToken = default)
    {
        List<Role> roles = await dbContext.Roles.AsNoTracking().ToListAsync(cancellationToken);

        List<Guid> roleIds =
        [
            .. roles
                .Where(role => role.Permissions.Any(permission =>
                    string.Equals(permission.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase)))
                .Select(role => role.Id)
        ];

        if (roleIds.Count == 0)
        {
            return [];
        }

        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        List<UserRole> grants = await dbContext.UserRoles
            .AsNoTracking()
            .Where(grant => roleIds.Contains(grant.RoleId))
            .ToListAsync(cancellationToken);

        return
        [
            .. grants
                .Where(grant => grant.IsActiveOn(today))
                .Select(grant => grant.UserId)
                .Distinct()
        ];
    }

    public async Task<IReadOnlyList<Guid>> GetActivePeopleWithPermissionAsync(string permissionCode, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Guid> holders = await GetUserIdsWithPermissionAsync(permissionCode, cancellationToken);
        return await dbContext.Users.AsNoTracking()
            .Where(user => holders.Contains(user.Id)
                && user.UserType != UserType.ApiClient
                && user.Status != UserStatus.Disabled
                && user.Status != UserStatus.Invited)
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> AnyGrantsAsync(IReadOnlyCollection<Guid> roleIds, string permissionCode, CancellationToken cancellationToken = default)
        => (await dbContext.Roles.AsNoTracking().Where(role => roleIds.Contains(role.Id)).ToListAsync(cancellationToken))
            .Exists(role => role.Permissions.Any(permission => string.Equals(permission.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase)));

    public async Task<IReadOnlyDictionary<string, Role>> GetTemplateRolesAsync(
        CancellationToken cancellationToken = default)
    {
        List<Role> roles = await dbContext.Roles
            .Where(role => role.TemplateCode != null)
            .ToListAsync(cancellationToken);

        // Tracked, not AsNoTracking: seeding tops up the permissions of a role it finds already
        // there, and an untracked entity would make those edits silently do nothing.
        return roles
            .Where(role => role.TemplateCode is not null)
            .GroupBy(role => role.TemplateCode!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
    }

    public void Add(Role role) => dbContext.Roles.Add(role);

    public void AddGrant(UserRole grant) => dbContext.UserRoles.Add(grant);

    public void RemoveGrant(UserRole grant) => dbContext.UserRoles.Remove(grant);
}
