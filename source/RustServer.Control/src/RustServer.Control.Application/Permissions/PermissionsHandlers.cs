using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Servers;

namespace RustServer.Control.Application.Permissions;

/// <summary>
/// Fresh Auth/Rust reconciliation. No preview state is persisted between requests.
/// </summary>
public sealed class GetPermissionsQueryHandler(
    IAuthPermissionsSource auth,
    IRustPermissionsStore rust)
{
    public async Task<PermissionsPreview> HandleAsync(CancellationToken cancellationToken)
    {
        var roster = await auth.ReadAsync(cancellationToken);
        var actual = await rust.ReadAsync(cancellationToken);
        return PermissionsPreviewBuilder.Create(roster, actual);
    }
}

/// <summary>
/// Serializes the complete read/recheck/apply scenario against Rust lifecycle mutations.
/// </summary>
public sealed class ApplyPermissionsCommandHandler(
    IAuthPermissionsSource auth,
    IRustPermissionsStore rust,
    IServerControl control,
    IServerMutationLock mutationLock,
    IOperationStore operations,
    IRconClient rcon)
{
    public Task<ApplyPermissionsResult> HandleAsync(string previewVersion, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(previewVersion))
            throw new PermissionsException("invalidPreviewVersion", 400, "previewVersion is required.");

        if (operations.HasActiveServerMutation())
            throw new PermissionsException("serverMutationInProgress", 409, "Another server mutation is in progress.");

        return mutationLock.ExecuteAsync(async () =>
        {
            if (operations.HasActiveServerMutation())
                throw new PermissionsException("serverMutationInProgress", 409, "Another server mutation is in progress.");

            // Do not trust a preceding GET or any cached Auth response.
            var roster = await auth.ReadAsync(cancellationToken);
            var snapshot = await rust.ReadAsync(cancellationToken);
            var preview = PermissionsPreviewBuilder.Create(roster, snapshot);

            if (preview.Status == "blocked")
                throw new PermissionsException("permissionsBlocked", 409,
                    "The permissions roster is incomplete or invalid.");

            if (preview.PreviewVersion != previewVersion)
                throw new PermissionsException("permissionsPreviewStale", 409,
                    "Permissions have changed since preview. Refresh before applying.");

            var changes = preview.Entries.Where(e => e.Action != "none").ToArray();
            var result = new ApplyPermissionsResult(
                changes.Count(e => e.Action == "add"),
                changes.Count(e => e.Action == "remove"),
                changes.Count(e => e.Action == "update"),
                preview.Entries.Count(e => e.Action == "none"));

            if (changes.Length == 0) return result;

            var status = await control.GetStatusAsync(cancellationToken);
            var desired = preview.Entries
                .Where(e => e.DesiredRole is not null)
                .ToDictionary(e => e.SteamId64, e => e.DesiredRole!, StringComparer.Ordinal);

            if (!status.IsRunning)
            {
                await rust.WriteAsync(snapshot, desired, cancellationToken);
                var verified = await rust.ReadAsync(cancellationToken);
                EnsureMatches(verified, desired, "permissionsFileVerificationFailed", 500);
            }
            else
            {
                if (!status.IsReady)
                    throw new PermissionsException("rustNotReady", 409,
                        "Rust is running but RCON is not ready.");
                await ApplyLiveAsync(preview.Entries, desired, cancellationToken);
            }

            return result;
        }, cancellationToken);
    }

    private async Task ApplyLiveAsync(
        IReadOnlyList<PermissionEntry> entries,
        IReadOnlyDictionary<string, string> desired,
        CancellationToken cancellationToken)
    {
        var executed = 0;
        try
        {
            // Grant new owners BEFORE revoking any owner, so an owner is never lost mid-plan.
            foreach (var entry in entries.Where(e => e.DesiredRole == "owner" && e.CurrentRole is null))
            {
                await RunAsync("ownerid " + entry.SteamId64 + " \"Control\" \"Auth\"", cancellationToken);
                executed++;
            }
            foreach (var entry in entries.Where(e => e.DesiredRole == "owner" && e.CurrentRole == "moderator"))
            {
                await RunAsync("removemoderator " + entry.SteamId64, cancellationToken);
                executed++;
                await RunAsync("ownerid " + entry.SteamId64 + " \"Control\" \"Auth\"", cancellationToken);
                executed++;
            }
            foreach (var entry in entries.Where(e => e.DesiredRole == "moderator" && e.CurrentRole is null))
            {
                await RunAsync("moderatorid " + entry.SteamId64 + " \"Control\" \"Auth\"", cancellationToken);
                executed++;
            }
            foreach (var entry in entries.Where(e => e.DesiredRole == "moderator" && e.CurrentRole == "owner"))
            {
                await RunAsync("removeowner " + entry.SteamId64, cancellationToken);
                executed++;
                await RunAsync("moderatorid " + entry.SteamId64 + " \"Control\" \"Auth\"", cancellationToken);
                executed++;
            }
            foreach (var entry in entries.Where(e => e.DesiredRole is null && e.CurrentRole == "moderator"))
            {
                await RunAsync("removemoderator " + entry.SteamId64, cancellationToken);
                executed++;
            }
            foreach (var entry in entries.Where(e => e.DesiredRole is null && e.CurrentRole == "owner"))
            {
                await RunAsync("removeowner " + entry.SteamId64, cancellationToken);
                executed++;
            }

            await RunAsync("server.writecfg", cancellationToken);
            executed++;

            // The write may appear a moment after the RCON command returns.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var verified = await rust.ReadAsync(cancellationToken);
                if (verified.Errors.Count == 0 &&
                    verified.Roles.Count == desired.Count &&
                    desired.All(pair => verified.Roles.TryGetValue(pair.Key, out var value) && value == pair.Value))
                    return;
                if (attempt < 4) await Task.Delay(250, cancellationToken);
            }
            throw new PermissionsException("permissionsRconPartialFailure", 502,
                "RCON commands were sent but persisted Rust permissions could not be verified. Manual reconciliation is required.");
        }
        catch (OperationCanceledException) when (executed > 0)
        {
            throw new PermissionsException("permissionsRconPartialFailure", 502,
                "Permission commands may have been partially applied. Verify Rust permissions before retrying.");
        }
        catch (PermissionsException exception) when (executed > 0 && exception.Code != "permissionsRconPartialFailure")
        {
            throw new PermissionsException("permissionsRconPartialFailure", 502,
                "Permission commands may have been partially applied. Verify Rust permissions before retrying.", exception);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new PermissionsException("permissionsRconPartialFailure", 502,
                executed > 0
                    ? "Permission commands may have been partially applied. Verify Rust permissions before retrying."
                    : "Rust RCON command failed before permissions could be applied.", exception);
        }
    }

    private async Task RunAsync(string command, CancellationToken cancellationToken)
    {
        // Every identifier in the command comes from validated, canonical numeric SteamID64.
        var response = await rcon.ExecuteCommandAsync(command, cancellationToken);
        var message = response.ResponseMessage ?? string.Empty;
        if (message.Contains("unknown command", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("invalid", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("failed", StringComparison.OrdinalIgnoreCase))
        {
            throw new PermissionsException("permissionsRconFailed", 502,
                "Rust rejected a permission command.");
        }
    }

    private static void EnsureMatches(RustPermissionsSnapshot actual,
        IReadOnlyDictionary<string, string> desired, string code, int status)
    {
        if (actual.Errors.Count > 0 || actual.Roles.Count != desired.Count ||
            desired.Any(pair => !actual.Roles.TryGetValue(pair.Key, out var role) || role != pair.Value))
            throw new PermissionsException(code, status, "Persisted Rust permissions differ from the requested state.");
    }
}
