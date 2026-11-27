using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using RustServer.Auth.Features.Authorization;
using RustServer.Auth.Infrastructure.Identity;

namespace RustServer.Auth.Infrastructure.Bootstrap;

public sealed class AdminSeeder
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration? _configuration;

    public AdminSeeder(UserManager<ApplicationUser> userManager, IConfiguration? configuration = null)
    {
        _userManager = userManager;
        _configuration = configuration;
    }

    public async Task SeedAsync()
    {
        if (await _userManager.Users.AnyAsync())
        {
            // Existing users and revoked roles are never changed by bootstrap.
            return;
        }

        string? userName = _configuration is null
            ? Environment.GetEnvironmentVariable("ADMIN_USERNAME")
            : _configuration["ADMIN_USERNAME"];
        string? password = _configuration is null
            ? Environment.GetEnvironmentVariable("ADMIN_PASSWORD")
            : _configuration["ADMIN_PASSWORD"];

        if (string.IsNullOrWhiteSpace(userName) ||
            string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Initial admin credentials are missing.");
        }

        var admin = new ApplicationUser
        {
            UserName = userName
        };

        var result = await _userManager.CreateAsync(admin, password);
        ValidateResult(result);

        await EnsureAdminRolesAsync(admin);
    }

    private async Task EnsureAdminRolesAsync(ApplicationUser admin)
    {
        foreach (string? role in new[] { RoleNames.Admin, RoleNames.Player })
        {
            if (await _userManager.IsInRoleAsync(admin, role))
            {
                continue;
            }

            var result = await _userManager.AddToRoleAsync(admin, role);

            ValidateResult(result);
        }
    }

    private static void ValidateResult(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }
    }
}

