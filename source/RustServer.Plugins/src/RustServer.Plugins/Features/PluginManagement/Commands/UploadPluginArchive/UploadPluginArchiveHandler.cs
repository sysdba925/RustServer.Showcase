using Microsoft.Extensions.Options;
using RustServer.Plugins.Features.PluginManagement.Baseline;
using RustServer.Plugins.Features.PluginManagement.Guards;
using RustServer.Plugins.Features.PluginManagement.Models;
using RustServer.Plugins.Features.PluginManagement.Models.Operations;
using RustServer.Plugins.Features.PluginManagement.Operations;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using RustServer.Plugins.Infrastructure.EnvironmentState;

namespace RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginArchive;

/// <summary>
/// Saves an opaque ZIP package in the plugin service state directory, NOT in
/// Rust Runtime or the Git workspaces. Does not extract ZIP entries or deploy.
/// </summary>
public sealed class UploadPluginArchiveHandler(
    IExclusiveMutationGuard guard,
    IEnvironmentStore environments,
    IBaselineStore baselines,
    IPluginRuntimeFiles runtimePlugins,
    IOperationReports reports,
    IOptions<PluginManagementStorageOptions> options,
    ILogger<UploadPluginArchiveHandler> logger)
{
    public async Task<UploadPluginArchiveResult> HandleAsync(
        ManagedFile plugin,
        ReadOnlyMemory<byte> archive,
        CancellationToken cancellationToken)
    {
        var lease = guard.TryAcquire();
        if (lease is null)
            return UploadPluginArchiveResult.Reject(
                "OperationInProgress", "Another Plugins mutation is in progress.");

        await using (lease)
        {
            if (await environments.GetAsync(cancellationToken) != PluginEnvironment.Staging)
                return UploadPluginArchiveResult.Reject(
                    "UploadNotAllowed", "Archive upload is allowed only in Staging + Development.");

            var baseline = await baselines.GetAsync(cancellationToken);
            if (baseline is null)
                return UploadPluginArchiveResult.Reject(
                    "BaselineNotInitialized", "Apply Development before uploading ZIP archives.");

            if (baseline.Environment != PluginEnvironment.Staging || baseline.Source.Kind != SourceKind.Development)
                return UploadPluginArchiveResult.Reject(
                    "UploadNotAllowed", "The applied Baseline must be Staging + Development.");

            PluginFileState pluginState;
            try
            {
                pluginState = await runtimePlugins.GetPluginStateAsync(plugin, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or RuntimeFilesException)
            {
                logger.LogWarning(exception, "Cannot check installed plugin for ZIP upload. Path={Path}", plugin.RuntimeRelativePath);
                return UploadPluginArchiveResult.Reject("RuntimeUnavailable", "Installed plugin files are unsafe or unavailable.");
            }

            if (pluginState == PluginFileState.Missing)
                return UploadPluginArchiveResult.Reject("PluginNotInstalled", "The selected plugin is not installed.");
            if (pluginState == PluginFileState.Conflict)
                return UploadPluginArchiveResult.Reject("PluginFileConflict", "The installed plugin has conflicting physical variants.");

            var report = reports.Begin(OperationType.UploadPluginArchive, baseline.Source,
                ["validate", "storeArchive"], initialPhase: "validate");
            report.SetFinalBaseline(baseline, baseline);
            report.CompleteStep("validate");
            report.SetPhase("storeArchive");

            var relativeArchive = "uploaded-archives/" + plugin.RepositoryRelativePath[..^3] + ".zip";
            string? temporary = null;
            try
            {
                var root = Path.GetFullPath(options.Value.StateRootPath);
                AssertSafeDirectoryChain(root);
                var directory = Path.Combine(root, "uploaded-archives");
                Directory.CreateDirectory(directory);
                AssertSafeDirectoryChain(directory);
                var destination = Path.Combine(directory, Path.GetFileName(relativeArchive));
                AssertRegularFileOrMissing(destination);

                bool changed = true;
                if (File.Exists(destination))
                {
                    var existing = await File.ReadAllBytesAsync(destination, cancellationToken);
                    changed = !existing.AsSpan().SequenceEqual(archive.Span);
                }
                if (changed)
                {
                    temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
                    await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                        FileShare.None, 81920, FileOptions.Asynchronous))
                    {
                        await output.WriteAsync(archive, cancellationToken);
                        await output.FlushAsync(cancellationToken);
                    }
                    AssertSafeDirectoryChain(directory);
                    AssertRegularFileOrMissing(destination);
                    File.Move(temporary, destination, overwrite: true);
                }
                report.CompleteStep("storeArchive");
                report.Succeed();
                logger.LogInformation("Stored opaque plugin ZIP. Plugin={Plugin}, Bytes={Bytes}, Changed={Changed}, OperationId={OperationId}",
                    plugin.RuntimeRelativePath, archive.Length, changed, report.Id);
                return new UploadPluginArchiveResult(true, changed, relativeArchive, report.Id.Value.ToString());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                or NotSupportedException)
            {
                report.FailStep("storeArchive");
                report.Fail(new OperationFailure(
                    "storeArchive", "ArchiveStoreFailed", "Unable to safely store ZIP archive."));
                logger.LogError(exception, "Failed to store ZIP. Plugin={Plugin}, OperationId={OperationId}",
                    plugin.RuntimeRelativePath, report.Id);
                return new UploadPluginArchiveResult(false, OperationId: report.Id.Value.ToString(),
                    ErrorCode: "ArchiveStoreFailed", ErrorMessage: "Unable to safely store ZIP archive.");
            }
            finally
            {
                if (temporary is not null && File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }

    private static void AssertSafeDirectoryChain(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var segment in full[current.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (File.Exists(current))
                throw new IOException("An archive storage path segment is a file.");
            if (Directory.Exists(current) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("An archive storage path contains a reparse point.");
        }
    }

    private static void AssertRegularFileOrMissing(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new IOException("The archive destination is not a safe regular file.");
    }
}
