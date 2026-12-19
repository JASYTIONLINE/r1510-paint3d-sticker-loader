using System.Text.Json;
using System.Text.Json.Serialization;

namespace Paint3DStickerLoader.Watcher;

// Copies new PNGs from Paint 3D's live Textures folder into the current project's vault folder.
public sealed class TexturesImport : IDisposable
{
    private readonly string _texturesDirectory;
    private readonly string _projectsJsonPath;
    private readonly string _librariesRoot;
    private readonly string _logPath;
    private readonly TimeSpan _debounce;
    private readonly object _gate = new();
    private readonly object _logGate = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounceTimer;
    private CancellationTokenSource? _retryCancel;
    private string? _currentProjectName;
    private bool _retrying;
    private bool _disposed;

    public TexturesImport(
        string texturesDirectory,
        string projectsJsonPath,
        string librariesRoot,
        string logPath,
        TimeSpan? debounce = null)
    {
        _texturesDirectory = texturesDirectory;
        _projectsJsonPath = projectsJsonPath;
        _librariesRoot = librariesRoot;
        _logPath = logPath;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(400);
    }

    public event EventHandler? StickersCopied;

    public static TexturesImport Production()
    {
        var paths = LibraryPaths.Production();
        return new TexturesImport(
            LibraryPaths.DefaultTexturesDirectory,
            paths.ProjectsJsonPath,
            paths.LibrariesRoot,
            paths.LogPath);
    }

    public void SetCurrentProject(string? projectName)
    {
        var name = projectName?.Trim();
        if (!IsUsableProjectName(name))
        {
            return;
        }

        lock (_gate)
        {
            _currentProjectName = name;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _watcher is not null || _retrying)
            {
                return;
            }

            _debounceTimer ??= new System.Threading.Timer(FlushPending, null, Timeout.Infinite, Timeout.Infinite);
            if (!TrySubscribeLocked(out var error))
            {
                AppendLog($"Textures watch failed: {error}");
                BeginRetryLocked();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _retryCancel?.Cancel();
            _retryCancel?.Dispose();
            _retryCancel = null;
            _retrying = false;
            DropWatcherLocked();

            _debounceTimer?.Dispose();
            _debounceTimer = null;
            _pending.Clear();
        }
    }

    private void OnTextureCreated(object sender, FileSystemEventArgs e)
    {
        Queue(e.FullPath);
    }

    private void OnTextureRenamed(object sender, RenamedEventArgs e)
    {
        Queue(e.FullPath);
    }

    private void OnWatchError(object sender, ErrorEventArgs e)
    {
        AppendLog($"Textures watch failed: {e.GetException().Message}");
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // Paint 3D can delete and recreate Textures, which kills this subscription.
            DropWatcherLocked();
            BeginRetryLocked();
        }
    }

    // Subscribe again after Access denied or a recreated Textures folder. Retry every 300ms.
    private void BeginRetryLocked()
    {
        if (_retrying || _disposed)
        {
            return;
        }

        _retrying = true;
        _retryCancel?.Dispose();
        _retryCancel = new CancellationTokenSource();
        var token = _retryCancel.Token;
        _ = Task.Run(() => RetryUntilSubscribedAsync(token));
    }

    private async Task RetryUntilSubscribedAsync(CancellationToken token)
    {
        var delay = TimeSpan.FromMilliseconds(300);
        var attempt = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                attempt++;
                AppendLog($"Textures watch retry {attempt} in {delay.TotalMilliseconds:0}ms");
                await Task.Delay(delay, token).ConfigureAwait(false);

                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    if (TrySubscribeLocked(out var error))
                    {
                        _retrying = false;
                        AppendLog("Textures watch subscribed");
                        return;
                    }

                    AppendLog($"Textures watch failed: {error}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_gate)
            {
                if (!_disposed && _watcher is null)
                {
                    _retrying = false;
                }
            }
        }
    }

    private bool TrySubscribeLocked(out string error)
    {
        error = "";
        try
        {
            if (!Directory.Exists(_texturesDirectory))
            {
                error = $"Textures folder is missing: {_texturesDirectory}";
                return false;
            }

            // Created and Renamed only. Paint 3D may drop several PNGs at once; Queue debounces that burst.
            var watcher = new FileSystemWatcher(_texturesDirectory)
            {
                Filter = "*.png",
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName
            };
            watcher.Created += OnTextureCreated;
            watcher.Renamed += OnTextureRenamed;
            watcher.Error += OnWatchError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void DropWatcherLocked()
    {
        if (_watcher is null)
        {
            return;
        }

        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    private void Queue(string fullPath)
    {
        if (!fullPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || _debounceTimer is null)
            {
                return;
            }

            _pending.Add(fullPath);
            // Restart the wait so a burst of creates is copied once.
            _debounceTimer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void FlushPending(object? state)
    {
        string[] files;
        lock (_gate)
        {
            if (_disposed || _pending.Count == 0)
            {
                return;
            }

            files = _pending.ToArray();
            _pending.Clear();
        }

        // Watcher-only logs the new PNG and does not copy it into a vault.
        if (WatcherConfig.LoadOrCreate(Path.Combine(_librariesRoot, "config.json")).WatcherOnly)
        {
            foreach (var source in files)
            {
                AppendLog($"textures changed: {Path.GetFileName(source)}");
            }

            return;
        }

        var projectName = ResolveProjectName();
        if (projectName is null)
        {
            AppendError("Sticker add skipped: no open Paint 3D project name.");
            return;
        }

        var destinationFolder = Path.Combine(_librariesRoot, projectName);
        var copied = 0;
        try
        {
            Directory.CreateDirectory(destinationFolder);
            foreach (var source in files)
            {
                if (CopyWhenReady(source, Path.Combine(destinationFolder, Path.GetFileName(source))))
                {
                    copied++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendError($"Sticker add failed: {ex.Message}");
            return;
        }

        if (copied > 0)
        {
            StickersCopied?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool CopyWhenReady(string source, string destination)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                if (!File.Exists(source))
                {
                    return false;
                }

                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    // Same name and size is already in the vault. Skip so a reload does not copy twice.
                    if (File.Exists(destination) && new FileInfo(destination).Length == input.Length)
                    {
                        return false;
                    }
                }

                File.Copy(source, destination, overwrite: true);
                return true;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException ex)
            {
                AppendError($"Sticker add failed: {ex.Message}");
                return false;
            }
        }

        AppendError($"Sticker add failed: could not read {Path.GetFileName(source)}");
        return false;
    }

    // Last-opened project: the WorkingFolder with the newest DateTime, same rule as startup sync.
    private string? ResolveProjectName()
    {
        var fromDisk = ReadNewestWorkingProjectName();
        if (!IsUsableProjectName(fromDisk))
        {
            return null;
        }

        lock (_gate)
        {
            _currentProjectName = fromDisk;
        }

        return fromDisk;
    }

    private string? ReadNewestWorkingProjectName()
    {
        if (!File.Exists(_projectsJsonPath))
        {
            return null;
        }

        try
        {
            string json;
            using (var stream = new FileStream(_projectsJsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                json = reader.ReadToEnd();
            }

            var entries = JsonSerializer.Deserialize<List<ProjectLine>>(json) ?? [];
            string? bestName = null;
            var bestStamp = double.MinValue;
            foreach (var entry in entries)
            {
                if (!ProjectsWatcher.IsWorkingFolder(entry.Path) || !IsUsableProjectName(entry.Name))
                {
                    continue;
                }

                if (bestName is null || entry.Stamp >= bestStamp)
                {
                    bestName = entry.Name!.Trim();
                    bestStamp = entry.Stamp;
                }
            }

            return bestName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppendError($"Sticker add could not read the open project: {ex.Message}");
            return null;
        }
    }

    private static bool IsUsableProjectName(string? projectName)
    {
        var name = projectName?.Trim() ?? "";
        return name.Length > 0
            && name is not "." and not ".."
            && !name.Equals("Untitled", StringComparison.OrdinalIgnoreCase)
            && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    private void AppendError(string message) => AppendLog(message);

    private void AppendLog(string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}";
        try
        {
            Directory.CreateDirectory(_librariesRoot);
            lock (_logGate)
            {
                File.AppendAllText(_logPath, line);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class ProjectLine
    {
        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("Path")]
        public string? Path { get; set; }

        [JsonPropertyName("DateTime")]
        public double Stamp { get; set; }
    }
}
