using Microsoft.EntityFrameworkCore;
using RustServer.Auth.Features.Authorization;
using RustServer.Auth.Infrastructure.Persistence;

namespace RustServer.Auth.Features.ServerPermissions;

public sealed class ServerPermissionsHandler(AuthDbContext database)
{
    public async Task<ServerPermissionsResponse> HandleAsync(CancellationToken cancellationToken)
    {
        // One SQL statement reads a consistent Identity snapshot, including absent logins.
        // Materialize completely before responding; database errors never yield a partial roster.
        var rows = await (
            from user in database.Users.AsNoTracking()
            join membership in database.UserRoles on user.Id equals membership.UserId
            join role in database.Roles on membership.RoleId equals role.Id
            where role.NormalizedName == "ADMIN" || role.NormalizedName == "MODERATOR"
            join login in database.UserLogins.Where(l => l.LoginProvider == "Steam")
                on user.Id equals login.UserId into logins
            from login in logins.DefaultIfEmpty()
            select new { user.Id, user.UserName, role.NormalizedName,
                ProviderKey = login == null ? null : login.ProviderKey }
        ).ToListAsync(cancellationToken);

        var users = rows.GroupBy(row => row.Id, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var ids = group.Select(row => SteamId64.Parse(row.ProviderKey))
                    .Distinct(StringComparer.Ordinal).ToArray();
                return new ServerPermissionsUser(group.Key, group.First().UserName,
                    ids.Length == 1 ? ids[0] : null,
                    group.Any(row => row.NormalizedName == "ADMIN") ? RoleNames.Admin : RoleNames.Moderator);
            }).ToArray();
        return new ServerPermissionsResponse(users);
    }
}
