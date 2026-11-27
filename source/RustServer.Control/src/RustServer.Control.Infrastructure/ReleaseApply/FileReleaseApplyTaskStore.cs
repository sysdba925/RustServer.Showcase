using System.Text.Json;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.Operations;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Durable Release Apply task store with explicit synchronization and atomic writes.</summary>
public sealed class FileReleaseApplyTaskStore : IReleaseApplyTaskStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, ReleaseApplyTask> _items;
    private readonly string _path;

    public FileReleaseApplyTaskStore(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _path = string.Empty;

        if (!string.IsNullOrWhiteSpace(options.StateRoot))
        {
            _path = Path.Combine(options.StateRoot, "operations.json");
        }

        _items = LoadTasks();
    }

    public ReleaseApplyTask? Get(Guid operationId)
    {
        lock (_gate)
        {
            return _items.GetValueOrDefault(operationId);
        }
    }

    public IReadOnlyList<ReleaseApplyTask> All()
    {
        lock (_gate)
        {
            var tasks = _items.Values.OrderBy(task => task.CreatedAt).ToArray();
            return tasks;
        }
    }

    public bool HasActive()
    {
        lock (_gate)
        {
            return _items.Values.Any(
                task => task.Status is OperationStatus.Pending or OperationStatus.Running);
        }
    }

    public void Create(ReleaseApplyTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        lock (_gate)
        {
            if (_items.ContainsKey(task.OperationId))
            {
                throw new InvalidOperationException(
                    $"Release Apply operation '{task.OperationId}' already exists.");
            }

            _items.Add(task.OperationId, task);

            try
            {
                Persist();
            }
            catch
            {
                _items.Remove(task.OperationId);
                throw;
            }
        }
    }

    public void Update(ReleaseApplyTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        lock (_gate)
        {
            if (!_items.TryGetValue(task.OperationId, out var previous))
            {
                throw new KeyNotFoundException(
                    $"Release Apply operation '{task.OperationId}' cannot be updated because it does not exist.");
            }

            _items[task.OperationId] = task;

            try
            {
                Persist();
            }
            catch
            {
                _items[task.OperationId] = previous;
                throw;
            }
        }
    }

    private Dictionary<Guid, ReleaseApplyTask> LoadTasks()
    {
        if (string.IsNullOrWhiteSpace(_path) || !File.Exists(_path))
        {
            return [];
        }

        var contents = File.ReadAllText(_path);
        var tasks = JsonSerializer.Deserialize<List<ReleaseApplyTask>>(contents);

        if (tasks is null)
        {
            throw new InvalidDataException($"Release Apply operation file '{_path}' contains no operations.");
        }

        return tasks.ToDictionary(task => task.OperationId);
    }

    private void Persist()
    {
        if (string.IsNullOrWhiteSpace(_path))
        {
            throw new ArgumentException(
                "Environment variable 'RUSTSERVER_RELEASE_APPLY_STATE_ROOT' is required before persisting Release Apply operations.",
                nameof(ReleaseApplyOptions.StateRoot));
        }

        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var tasks = _items.Values.ToArray();
                JsonSerializer.Serialize(stream, tasks);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
