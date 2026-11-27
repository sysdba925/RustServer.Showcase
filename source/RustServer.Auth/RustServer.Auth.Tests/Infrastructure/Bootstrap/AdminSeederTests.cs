using RustServer.Auth.Features.Authorization;
using RustServer.Auth.Infrastructure.Bootstrap;
using RustServer.Auth.Tests.Infrastructure.Testing;

namespace RustServer.Auth.Tests.Infrastructure.Bootstrap;

public sealed class AdminSeederTests
{
    private const string AdminUserName = "initial-admin";
    private const string AdminPassword = "AdminPassword!123";

    [Fact]
    public async Task SeedAsync_NewAdmin_AssignsAdminAndPlayerRoles()
    {
        await using IdentityTestHost host = await IdentityTestHost.CreateAsync();
        using var environment = CreateAdminEnvironment();

        var seeder = new AdminSeeder(host.Users);

        await seeder.SeedAsync();

        var admin = await host.Users.FindByNameAsync(AdminUserName);

        Assert.NotNull(admin);
        Assert.True(await host.Users.IsInRoleAsync(admin, RoleNames.Admin));
        Assert.True(await host.Users.IsInRoleAsync(admin, RoleNames.Player));
    }

    [Fact]
    public async Task SeedAsync_ExistingAdmin_DoesNotRestoreRevokedRole()
    {
        await using IdentityTestHost host = await IdentityTestHost.CreateAsync();
        using var environment = CreateAdminEnvironment();
        var existingAdmin = await host.CreateUserAsync(AdminUserName);
        Assert.True((await host.Users.AddToRoleAsync(existingAdmin, RoleNames.Admin)).Succeeded);
        Assert.True((await host.Users.RemoveFromRoleAsync(existingAdmin, RoleNames.Admin)).Succeeded);

        Assert.True(
            (await host.Users.AddToRoleAsync(existingAdmin, RoleNames.Player)).Succeeded);

        var seeder = new AdminSeeder(host.Users);

        await seeder.SeedAsync();

        Assert.False(await host.Users.IsInRoleAsync(existingAdmin, RoleNames.Admin));
        Assert.True(await host.Users.IsInRoleAsync(existingAdmin, RoleNames.Player));
    }

    [Fact]
    public async Task SeedAsync_ExistingAdmin_DoesNotRequireInitialCredentials()
    {
        await using IdentityTestHost host = await IdentityTestHost.CreateAsync();
        var existingAdmin = await host.CreateUserAsync(AdminUserName);
        Assert.True((await host.Users.AddToRoleAsync(existingAdmin, RoleNames.Admin)).Succeeded);
        Assert.True((await host.Users.RemoveFromRoleAsync(existingAdmin, RoleNames.Admin)).Succeeded);
        Assert.True(
            (await host.Users.AddToRoleAsync(existingAdmin, RoleNames.Player)).Succeeded);

        var seeder = new AdminSeeder(host.Users);

        await seeder.SeedAsync();

        Assert.False(await host.Users.IsInRoleAsync(existingAdmin, RoleNames.Admin));
        Assert.True(await host.Users.IsInRoleAsync(existingAdmin, RoleNames.Player));
    }

    [Fact]
    public async Task SeedAsync_MissingHistoricalUser_DoesNotInferInstallerOrChangeOtherUsers()
    {
        await using IdentityTestHost host = await IdentityTestHost.CreateAsync();
        var otherAdmin = await host.CreateUserAsync("other-admin");
        Assert.True((await host.Users.AddToRoleAsync(otherAdmin, RoleNames.Admin)).Succeeded);
        var seeder = new AdminSeeder(host.Users);
        await seeder.SeedAsync();
        Assert.Null(await host.Users.FindByNameAsync(AdminUserName));
        Assert.True(await host.Users.IsInRoleAsync(otherAdmin, RoleNames.Admin));
        Assert.False(await host.Users.IsInRoleAsync(otherAdmin, RoleNames.Player));
    }

    private static EnvironmentVariableScope CreateAdminEnvironment() =>
        new(
            ("ADMIN_USERNAME", AdminUserName),
            ("ADMIN_PASSWORD", AdminPassword));

}

