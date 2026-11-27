using System.Text.Json;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Atomically writes the durable snapshot, independently of the worker process lifetime.</summary>
public sealed class FileReleaseApplySessionStore : IReleaseApplySessionStore
{
    private readonly string _path;

    public FileReleaseApplySessionStore(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _path = string.Empty;

        if (!string.IsNullOrWhiteSpace(options.StateRoot))
        {
            _path = Path.Combine(options.StateRoot, "session.json");
        }
    }

    public async Task<ReleaseApplySession?> LoadAsync(CancellationToken cancellationToken = default)
    {
        var path = RequirePath();

        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        var session = await JsonSerializer.DeserializeAsync<ReleaseApplySession>(
            stream, cancellationToken: cancellationToken);

        if (session is null)
        {
            throw new InvalidDataException($"Release Apply session file '{path}' contains no session.");
        }

        return session;
    }

    public async Task SaveAsync(ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var path = RequirePath();
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(directory, ".session-" + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, session, cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = RequirePath();

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string RequirePath()
    {
        if (string.IsNullOrWhiteSpace(_path))
        {
            throw new ArgumentException(
                "Environment variable 'RUSTSERVER_RELEASE_APPLY_STATE_ROOT' is required before persisting Release Apply sessions.",
                nameof(ReleaseApplyOptions.StateRoot));
        }

        return _path;
    }
}
