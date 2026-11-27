using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RustServer.Auth.Features.Authorization;
using RustServer.Auth.Features.ServerPermissions;
using RustServer.Auth.Infrastructure.Bootstrap;
using RustServer.Auth.Infrastructure.Persistence;
using RustServer.Auth.Tests.Infrastructure.Testing;

namespace RustServer.Auth.Tests.Features.ServerPermissions;

public sealed class ServerPermissionsTests
{
    private const string Id = "76561198123456789";

    [Theory]
    [InlineData(Id, Id)]
    [InlineData("https://steamcommunity.com/openid/id/" + Id, Id)]
    [InlineData("http://steamcommunity.com/openid/id/" + Id, Id)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" " + Id, null)]
    [InlineData("0" + Id, null)]
    [InlineData("76561197960265728", null)]
    [InlineData("99999999999999999", null)]
    [InlineData("https://evil.example/openid/id/" + Id, null)]
    [InlineData("https://steamcommunity.com/openid/id/" + Id + "?x=1", null)]
    [InlineData("https://steamcommunity.com/openid/id/" + Id + "/", null)]
    [InlineData("https://steamcommunity.com@evil.example/openid/id/" + Id, null)]
    public void ParsesOnlyCanonicalIndividualSteamIds(string? input, string? expected) =>
        Assert.Equal(expected, SteamId64.Parse(input));

    [Fact]
    public async Task Roster_IncludesAllPrivilegedUsers_AdminWins_AndKeepsDuplicateIdsVisible()
    {
        await using var host = await IdentityTestHost.CreateAsync();
        var admin = await host.CreateUserAsync("admin");
        var moderator = await host.CreateUserAsync("moderator");
        var missing = await host.CreateUserAsync("missing");
        var invalid = await host.CreateUserAsync("invalid");
        var ambiguous = await host.CreateUserAsync("ambiguous");
        var player = await host.CreateUserAsync("player");
        Assert.True((await host.Users.AddToRolesAsync(admin, [RoleNames.Admin, RoleNames.Moderator])).Succeeded);
        foreach (var user in new[] { moderator, missing, invalid, ambiguous })
            Assert.True((await host.Users.AddToRoleAsync(user, RoleNames.Moderator)).Succeeded);
        Assert.True((await host.Users.AddToRoleAsync(player, RoleNames.Player)).Succeeded);
        Assert.True((await host.Users.AddLoginAsync(admin, new UserLoginInfo("Steam", Id, "Steam"))).Succeeded);
        Assert.True((await host.Users.AddLoginAsync(moderator, new UserLoginInfo("Steam", "https://steamcommunity.com/openid/id/" + Id, "Steam"))).Succeeded);
        Assert.True((await host.Users.AddLoginAsync(invalid, new UserLoginInfo("Steam", "invalid", "Steam"))).Succeeded);
        Assert.True((await host.Users.AddLoginAsync(missing, new UserLoginInfo("Google", Id, "Google"))).Succeeded);
        foreach (string key in new[] { "76561198123456790", "76561198123456791" })
            Assert.True((await host.Users.AddLoginAsync(ambiguous, new UserLoginInfo("Steam", key, "Steam"))).Succeeded);

        var handler = new ServerPermissionsHandler(host.Services.GetRequiredService<AuthDbContext>());
        var roster = await handler.HandleAsync(default);
        Assert.Equal(5, roster.Users.Count);
        Assert.Equal(roster.Users.Select(u => u.UserId).OrderBy(id => id, StringComparer.Ordinal), roster.Users.Select(u => u.UserId));
        Assert.Equal(RoleNames.Admin, roster.Users.Single(u => u.UserId == admin.Id).Role);
        Assert.Equal(2, roster.Users.Count(u => u.SteamId64 == Id));
        foreach (var user in new[] { missing, invalid, ambiguous })
            Assert.Null(roster.Users.Single(u => u.UserId == user.Id).SteamId64);
        Assert.Equal(roster.Users, (await handler.HandleAsync(default)).Users);
    }

    [Fact]
    public async Task EquivalentLoginsNormalize_ButMixedInvalidLoginBlocksUser()
    {
        await using var host = await IdentityTestHost.CreateAsync();
        var user = await host.CreateUserAsync("admin");
        Assert.True((await host.Users.AddToRoleAsync(user, RoleNames.Admin)).Succeeded);
        foreach (string key in new[] { Id, "http://steamcommunity.com/openid/id/" + Id })
            Assert.True((await host.Users.AddLoginAsync(user, new UserLoginInfo("Steam", key, "Steam"))).Succeeded);
        var handler = new ServerPermissionsHandler(host.Services.GetRequiredService<AuthDbContext>());
        Assert.Equal(Id, Assert.Single((await handler.HandleAsync(default)).Users).SteamId64);
        Assert.True((await host.Users.AddLoginAsync(user, new UserLoginInfo("Steam", "bad-key", "Steam"))).Succeeded);
        Assert.Null(Assert.Single((await handler.HandleAsync(default)).Users).SteamId64);
    }

    [Fact]
    public async Task EmptyRosterIsComplete_AndDatabaseFailureDoesNotBecomeEmptyRoster()
    {
        await using var host = await IdentityTestHost.CreateAsync();
        var database = host.Services.GetRequiredService<AuthDbContext>();
        var handler = new ServerPermissionsHandler(database);
        Assert.Empty((await handler.HandleAsync(default)).Users);
        await database.Database.EnsureDeletedAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => handler.HandleAsync(default));
    }

    [Fact]
    public async Task RoleSeed_IsIdempotent()
    {
        await using var host = await IdentityTestHost.CreateAsync();
        var roles = host.Services.GetRequiredService<RoleManager<IdentityRole>>();
        var seeder = new RoleSeeder(roles);
        await seeder.SeedAsync();
        await seeder.SeedAsync();
        Assert.True(await roles.RoleExistsAsync(RoleNames.Moderator));
        Assert.Equal(3, roles.Roles.Count());
    }

    [Fact]
    public async Task AnonymousEndpointAndOpenApi_MatchContract()
    {
        using var factory = new AuthWebApplicationFactory(environmentName: "Development");
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var json = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/internal/server-permissions");
        Assert.Equal(new[] { "users" }, json.EnumerateObject().Select(p => p.Name));
        var user = json.GetProperty("users")[0];
        Assert.Equal(new[] { "role", "steamId64", "userId", "userName" }, user.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, user.GetProperty("steamId64").ValueKind);
        var schema = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/openapi/v1.json");
        var operation = schema.GetProperty("paths").GetProperty("/api/internal/server-permissions").GetProperty("get");
        Assert.False(operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0);
        Assert.True(operation.GetProperty("responses").TryGetProperty("200", out _));
    }

}
