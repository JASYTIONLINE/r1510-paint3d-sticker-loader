using System.Text.Json;
using System.Text.Json.Serialization;

namespace Paint3DStickerLoader.Watcher;

// Polls Projects.json. A project open is a new or changed WorkingFolder line, not a Checkpoint.
public sealed class ProjectsWatcher : IDisposable
{
    private readonly LibraryPaths _paths;
    private readonly TimeSpan _interval;
    private readonly Dictionary<string, WorkingSignature> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenCheckpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _baselineTaken;

    public ProjectsWatcher(LibraryPaths paths, TimeSpan? pollInterval = null)
    {
        _paths = paths;
        _interval = pollInterval ?? TimeSpan.FromMilliseconds(300);
    }

    public event EventHandler<ProjectOpenedEventArgs>? ProjectOpened;

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null)
            {
                return;
            }

            Directory.CreateDirectory(_paths.LibrariesRoot);
            var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
            AppendLog($"watcher started; toggle={config.Toggle}; watcherOnly={config.WatcherOnly}; poll={_interval.TotalSeconds:0.#}s");

            _cancellation = new CancellationTokenSource();
            _loop = Task.Run(() => RunAsync(_cancellation.Token));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cancellation?.Cancel();
            _cancellation?.Dispose();
            _cancellation = null;
            _loop = null;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await PollOnceAsync(cancellationToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_paths.ProjectsJsonPath))
        {
            return;
        }

        string json;
        try
        {
            json = await ReadSharedAsync(_paths.ProjectsJsonPath, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            AppendLog($"read failed: {ex.Message}");
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            AppendLog($"read failed: {ex.Message}");
            return;
        }

        List<ProjectRecord> entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<ProjectRecord>>(json) ?? [];
        }
        catch (JsonException ex)
        {
            AppendLog($"Projects.json is not readable yet: {ex.Message}");
            return;
        }

        var byId = new Dictionary<string, ProjectRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.Id))
            {
                byId[entry.Id] = entry;
            }
        }

        var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
        var opened = new List<ProjectOpenedEventArgs>();

        foreach (var entry in entries)
        {
            // Checkpoints are saved copies. Only WorkingFolder lines mean a project was opened.
            if (!IsWorkingFolder(entry.Path))
            {
                continue;
            }

            var signature = new WorkingSignature(entry.Path, entry.Stamp);
            var isNew = !_seen.TryGetValue(entry.Id, out var previous);
            var changed = !isNew && previous != signature;
            _seen[entry.Id] = signature;

            // The first poll records what is already open and does not raise.
            if (!_baselineTaken || (!isNew && !changed))
            {
                continue;
            }

            var checkpointName = ResolveCheckpointFolder(entry, byId);
            var args = new ProjectOpenedEventArgs(entry.Name, checkpointName, entry.Path);
            if (config.WatcherOnly)
            {
                AppendLog($"project open: name=\"{args.ProjectName}\" checkpoint=\"{args.CheckpointFolderName}\" path=\"{args.WorkingFolderPath}\"");
                continue;
            }

            if (!config.IsOn)
            {
                AppendLog($"project open ignored (toggle off): {args.ProjectName} / {args.CheckpointFolderName}");
                continue;
            }

            AppendLog($"project open: name=\"{args.ProjectName}\" checkpoint=\"{args.CheckpointFolderName}\" path=\"{args.WorkingFolderPath}\"");
            opened.Add(args);
        }

        // A new Checkpoint path is Save As. A normal save rewrites an existing path.
        foreach (var entry in entries)
        {
            if (IsWorkingFolder(entry.Path) || string.IsNullOrWhiteSpace(entry.Path))
            {
                continue;
            }

            var isNewCheckpoint = _seenCheckpoints.Add(entry.Path);
            if (_baselineTaken && isNewCheckpoint)
            {
                AppendLog($"save as: name=\"{entry.Name}\" path=\"{entry.Path}\"");
            }
        }

        _baselineTaken = true;

        foreach (var args in opened)
        {
            ProjectOpened?.Invoke(this, args);
        }
    }

    private void AppendLog(string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}";
        try
        {
            Directory.CreateDirectory(_paths.LibrariesRoot);
            lock (_gate)
            {
                File.AppendAllText(_paths.LogPath, line);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static async Task<string> ReadSharedAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static bool IsWorkingFolder(string? path)
    {
        var folder = FolderName(path);
        return folder.Equals("WorkingFolder", StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith("WorkingFolder (", StringComparison.OrdinalIgnoreCase);
    }

    internal static string FolderName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        var normalized = path.Replace('/', '\\').TrimEnd('\\');
        var slash = normalized.LastIndexOf('\\');
        return slash >= 0 ? normalized[(slash + 1)..] : normalized;
    }

    private static string ResolveCheckpointFolder(ProjectRecord working, IReadOnlyDictionary<string, ProjectRecord> byId)
    {
        if (string.IsNullOrWhiteSpace(working.SourceId))
        {
            return "";
        }

        if (!byId.TryGetValue(working.SourceId, out var source))
        {
            return "";
        }

        return FolderName(source.Path);
    }

    private readonly record struct WorkingSignature(string Path, double Stamp);

    // Projects.json row. DateTime is a FILETIME number; Path is Projects\WorkingFolder (n) or Projects\Checkpoint (n).
    private sealed class ProjectRecord
    {
        public string Id { get; set; } = "";

        public string SourceId { get; set; } = "";

        public string Name { get; set; } = "";

        [JsonPropertyName("DateTime")]
        public double Stamp { get; set; }

        public string Path { get; set; } = "";
    }
}
