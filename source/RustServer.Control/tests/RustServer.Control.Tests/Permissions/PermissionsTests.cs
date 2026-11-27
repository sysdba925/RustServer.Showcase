using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Api.Permissions;
using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Permissions;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.Permissions;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests.Permissions;

public sealed class PermissionsTests
{
    private const string Owner = "76561198123456789";
    private const string Mod = "76561198123456790";
    private const string Former = "76561198123456791";

    [Fact]
    public void Preview_ProducesAllFourActionsInStableOrder()
    {
        var roster = Roster(
            new AuthPermissionUser("a", "owner", Owner, "Admin"),
            new AuthPermissionUser("b", "mod", Mod, "Moderator"));
        var current = Snapshot((Owner, "moderator"), (Former, "owner"));
        var preview = PermissionsPreviewBuilder.Create(roster, current);
        Assert.Equal("changesPending", preview.Status);
        Assert.Equal(2, preview.DesiredCount);
        Assert.Equal(2, preview.CurrentCount);
        Assert.Collection(preview.Entries,
            e => { Assert.Equal(Owner, e.SteamId64); Assert.Equal("update", e.Action); },
            e => { Assert.Equal(Mod, e.SteamId64); Assert.Equal("add", e.Action); },
            e => { Assert.Equal(Former, e.SteamId64); Assert.Equal("remove", e.Action); });
        Assert.NotNull(preview.PreviewVersion);
        var unchanged = PermissionsPreviewBuilder.Create(Roster(new AuthPermissionUser("a", "owner", Owner, "Admin")),
            Snapshot((Owner, "owner")));
        Assert.Equal("inSync", unchanged.Status);
        Assert.Equal("none", Assert.Single(unchanged.Entries).Action);
    }

    [Fact]
    public void Preview_HashIsStableAndChangesWhenAnyRoleChanges()
    {
        var a = Roster(new AuthPermissionUser("a", "owner", Owner, "Admin"), new AuthPermissionUser("b", "mod", Mod, "Moderator"));
        var b = Roster(new AuthPermissionUser("b", "mod", Mod, "Moderator"), new AuthPermissionUser("a", "owner", Owner, "Admin"));
        var actual = Snapshot((Owner, "owner"));
        Assert.Equal(PermissionsPreviewBuilder.Create(a, actual).PreviewVersion,
            PermissionsPreviewBuilder.Create(b, actual).PreviewVersion);
        Assert.NotEqual(PermissionsPreviewBuilder.Create(a, actual).PreviewVersion,
            PermissionsPreviewBuilder.Create(a, Snapshot((Owner, "moderator"))).PreviewVersion);
    }

    [Fact]
    public void Preview_BlocksMissingOrDuplicateSteamAndNoOwner()
    {
        var preview = PermissionsPreviewBuilder.Create(Roster(
            new AuthPermissionUser("a", "admin", Owner, "Admin"),
            new AuthPermissionUser("b", "mod", null, "Moderator"),
            new AuthPermissionUser("c", "dup", Owner, "Moderator")), Snapshot());
        Assert.Equal("blocked", preview.Status);
        Assert.Null(preview.PreviewVersion);
        Assert.Contains(preview.Issues, i => i.Code == "missingSteamId");
        Assert.Contains(preview.Issues, i => i.Code == "duplicateSteamId");
        var withoutOwner = PermissionsPreviewBuilder.Create(
            Roster(new AuthPermissionUser("a", "mod", Mod, "Moderator")), Snapshot());
        Assert.Contains(withoutOwner.Issues, i => i.Code == "noOwner");
    }

    [Fact]
    public void RustParser_PreservesUnrelatedLinesButBlocksAmbiguousPrivileges()
    {
        const string content = "// hello\nset fps 40\nownerid 76561198123456789 \"one\" \"why\"\nmoderatorid bad-id\n";
        var state = RustUsersConfigPermissionsStore.Parse(content);
        Assert.Equal("owner", state.Roles[Owner]);
        Assert.Contains("// hello", state.UnmanagedLines);
        Assert.Contains("set fps 40", state.UnmanagedLines);
        Assert.Single(state.Errors);
        var duplicate = RustUsersConfigPermissionsStore.Parse(
            "ownerid " + Owner + "\nmoderatorid " + Owner + "\n");
        Assert.Single(duplicate.Errors);
    }

    [Fact]
    public async Task RustFile_RewritesAtomicallyAndPreservesComments()
    {
        var root = Path.Combine(Path.GetTempPath(), "rust-permissions-" + Guid.NewGuid().ToString("N"));
        var cfg = Path.Combine(root, "server", "test", "cfg");
        Directory.CreateDirectory(cfg);
        try
        {
            var path = Path.Combine(cfg, "users.cfg");
            await File.WriteAllTextAsync(path, "// keep\nother setting\nownerid " + Former + " \"old\"\n");
            var store = new RustUsersConfigPermissionsStore(new RustServerControlOptions
            {
                RustServerDataPath = root, RustServerIdentity = "test"
            });
            var prior = await store.ReadAsync(default);
            await store.WriteAsync(prior, new Dictionary<string, string> { [Owner] = "owner" }, default);
            var result = await store.ReadAsync(default);
            Assert.Equal("owner", result.Roles[Owner]);
            Assert.False(result.Roles.ContainsKey(Former));
            Assert.Contains("// keep", await File.ReadAllTextAsync(path));
            Assert.Contains("other setting", await File.ReadAllTextAsync(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task RustFile_RejectsSymlinkAndTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), "rust-permissions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var invalid = new RustUsersConfigPermissionsStore(new RustServerControlOptions
            {
                RustServerDataPath = root, RustServerIdentity = "../elsewhere"
            });
            await Assert.ThrowsAsync<PermissionsException>(() => invalid.ReadAsync(default));
            if (OperatingSystem.IsLinux())
            {
                var cfg = Path.Combine(root, "server", "test", "cfg");
                Directory.CreateDirectory(cfg);
                File.CreateSymbolicLink(Path.Combine(cfg, "users.cfg"), "/etc/passwd");
                var store = new RustUsersConfigPermissionsStore(new RustServerControlOptions
                {
                    RustServerDataPath = root, RustServerIdentity = "test"
                });
                await Assert.ThrowsAsync<PermissionsException>(() => store.ReadAsync(default));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Get_IsReadOnlyAndApplyStoppedIsIdempotent()
    {
        using var factory = new PermissionsFactory();
        using var client = factory.CreateClient();
        var previewResponse = await client.GetAsync("/api/server/permissions");
        var preview = await previewResponse.Content.ReadFromJsonAsync<PermissionsPreview>();
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        Assert.NotNull(preview);
        Assert.Empty(factory.Rust.Writes);
        var first = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(preview.PreviewVersion!));
        var report = await first.Content.ReadFromJsonAsync<ApplyPermissionsResult>();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(1, report!.Added);
        Assert.Single(factory.Rust.Writes);
        var next = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        Assert.Equal("inSync", next!.Status);
        var second = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(next.PreviewVersion!));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(factory.Rust.Writes);
    }

    [Fact]
    public async Task Apply_RejectsStalePreviewBeforeMutations()
    {
        using var factory = new PermissionsFactory();
        using var client = factory.CreateClient();
        var preview = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        factory.Auth.Users = Roster(new AuthPermissionUser("changed", "new owner", Mod, "Admin"));
        var response = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(preview!.PreviewVersion!));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("permissionsPreviewStale", await response.Content.ReadAsStringAsync());
        Assert.Empty(factory.Rust.Writes);
    }

    [Fact]
    public async Task Apply_RejectsBlockedRosterAndActiveMutations()
    {
        using var factory = new PermissionsFactory();
        using var client = factory.CreateClient();
        factory.Auth.Users = Roster(new AuthPermissionUser("no-steam", "owner", null, "Admin"));
        var blocked = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        Assert.Equal("blocked", blocked!.Status);
        var rejection = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest("v1:old"));
        Assert.Equal(HttpStatusCode.Conflict, rejection.StatusCode);
        Assert.Empty(factory.Rust.Writes);

        factory.Auth.Users = Roster(new AuthPermissionUser("a", "owner", Owner, "Admin"));
        var good = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        Assert.NotNull(factory.Operations.TryCreateServerMutation(OperationType.Wipe));
        var busy = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(good!.PreviewVersion!));
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Empty(factory.Rust.Writes);
    }

    [Fact]
    public async Task ApplyRunning_UsesRconAndPersistsWithoutDirectFileWrite()
    {
        using var factory = new PermissionsFactory { Running = true };
        using var client = factory.CreateClient();
        factory.Rust.Actual[Former] = "owner";
        var preview = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        var response = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(preview!.PreviewVersion!));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(factory.Rust.Writes);
        Assert.StartsWith("ownerid " + Owner, factory.Rcon.Commands[0]);
        Assert.Contains("removeowner " + Former, factory.Rcon.Commands);
        Assert.Equal("server.writecfg", factory.Rcon.Commands.Last());
        Assert.Equal("owner", factory.Rust.Actual[Owner]);
    }

    [Fact]
    public async Task ApplyRunning_ReportsPartialRconFailure()
    {
        using var factory = new PermissionsFactory { Running = true };
        using var client = factory.CreateClient();
        factory.Rcon.FailAfter = 1;
        var preview = await client.GetFromJsonAsync<PermissionsPreview>("/api/server/permissions");
        var response = await client.PostAsJsonAsync("/api/server/permissions/apply",
            new ApplyPermissionsRequest(preview!.PreviewVersion!));
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("permissionsRconPartialFailure", await response.Content.ReadAsStringAsync());
        Assert.Empty(factory.Rust.Writes);
    }

    private static AuthPermissionsRoster Roster(params AuthPermissionUser[] users) => new(users);

    private static RustPermissionsSnapshot Snapshot(params (string Id, string Role)[] entries) =>
        new(entries.ToDictionary(x => x.Id, x => x.Role), [], null, []);

    private sealed class PermissionsFactory : WebApplicationFactory<Program>
    {
        public FakeAuth Auth { get; } = new() { Users = Roster(new AuthPermissionUser("a", "owner", Owner, "Admin")) };
        public FakeRust Rust { get; } = new();
        public InMemoryOperationStore Operations { get; } = new(TimeProvider.System);
        public RecordingRcon Rcon { get; }
        public bool Running { get; set; }

        public PermissionsFactory() { Rcon = new RecordingRcon(Rust); }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAuthPermissionsSource>();
                services.RemoveAll<IRustPermissionsStore>();
                services.RemoveAll<IServerControl>();
                services.RemoveAll<IRconClient>();
                services.RemoveAll<IOperationStore>();
                services.AddSingleton<IAuthPermissionsSource>(Auth);
                services.AddSingleton<IRustPermissionsStore>(Rust);
                services.AddSingleton<IServerControl>(new FakeServer(this));
                services.AddSingleton<IRconClient>(Rcon);
                services.AddSingleton<IOperationStore>(Operations);
            });
        }
    }

    private sealed class FakeAuth : IAuthPermissionsSource
    {
        public AuthPermissionsRoster Users { get; set; } = Roster();
        public Task<AuthPermissionsRoster> ReadAsync(CancellationToken ct) => Task.FromResult(Users);
    }

    private sealed class FakeRust : IRustPermissionsStore
    {
        public Dictionary<string, string> Actual { get; } = new(StringComparer.Ordinal);
        public List<string> Writes { get; } = [];
        public Task<RustPermissionsSnapshot> ReadAsync(CancellationToken ct) =>
            Task.FromResult(Snapshot(Actual.Select(p => (p.Key, p.Value)).ToArray()));

        public Task WriteAsync(RustPermissionsSnapshot expected, IReadOnlyDictionary<string, string> desired,
            CancellationToken ct)
        {
            Actual.Clear();
            foreach (var pair in desired) Actual.Add(pair.Key, pair.Value);
            Writes.Add("write");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeServer(PermissionsFactory factory) : IServerControl
    {
        public Task<ServerStatus> GetStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new ServerStatus(factory.Running, factory.Running));
        public Task<ServerStatus> StartAsync(CancellationToken ct = default) => GetStatusAsync(ct);
        public Task<ServerStatus> StopAsync(CancellationToken ct = default) => GetStatusAsync(ct);
        public Task<ServerStatus> RestartAsync(CancellationToken ct = default) => GetStatusAsync(ct);
    }

    private sealed class RecordingRcon(FakeRust rust) : IRconClient
    {
        private readonly Dictionary<string, string> _pending = new(StringComparer.Ordinal);
        public List<string> Commands { get; } = [];
        public int FailAfter { get; set; } = int.MaxValue;

        public Task<RconCommandResult> ExecuteCommandAsync(string command, CancellationToken ct = default)
        {
            if (Commands.Count >= FailAfter)
                throw new RconClientException("Untrusted diagnostic", new InvalidOperationException());
            if (Commands.Count == 0)
                foreach (var entry in rust.Actual) _pending[entry.Key] = entry.Value;
            Commands.Add(command);
            var tokens = command.Split(' ');
            if (tokens[0] == "ownerid") _pending[tokens[1]] = "owner";
            if (tokens[0] == "moderatorid") _pending[tokens[1]] = "moderator";
            if (tokens[0] == "removeowner" || tokens[0] == "removemoderator") _pending.Remove(tokens[1]);
            if (command == "server.writecfg")
            {
                rust.Actual.Clear();
                foreach (var pair in _pending) rust.Actual[pair.Key] = pair.Value;
            }
            return Task.FromResult(new RconCommandResult("ok"));
        }

        public Task<RconConnectionState> GetConnectionStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(RconConnectionState.Connected);
    }
}
