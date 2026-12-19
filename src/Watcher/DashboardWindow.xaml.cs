using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Paint3DStickerLoader.Watcher;

// Vault list for StickerLibraries. X hides to the tray; only Exit stops the watcher.
public partial class DashboardWindow : Window
{
    public const string ExitWarning =
        "This will shut the watcher off and you will need to start it from Programs again. If you just want to close this dashboard, hit the minimize button.";

    public const string NewArchiveWarning =
        "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it.";

    private readonly LibraryPaths _paths;
    private readonly Forms.NotifyIcon _tray;
    private readonly FileSystemWatcher _libraryWatcher;
    private int _refreshQueued;
    private bool _exitConfirmed;
    private bool _loadingToggle;
    private bool _trayRemoved;
    private bool _libraryWatcherStopped;

    public DashboardWindow(string title, LibraryPaths paths)
    {
        InitializeComponent();
        Title = title;
        HeaderTitle.Text = title;
        _paths = paths;
        _tray = CreateTrayIcon(title);
        Directory.CreateDirectory(_paths.LibrariesRoot);
        _libraryWatcher = CreateLibraryWatcher();
        LoadToggle();
        RefreshArchives();
        // After the first list load, fill gaps from live Textures if Paint 3D is already open.
        SyncLiveTexturesIfPaintIsRunning();
    }

    private Forms.NotifyIcon CreateTrayIcon(string title)
    {
        var tray = new Forms.NotifyIcon
        {
            Icon = CreateTrayGlyph(),
            Text = title,
            Visible = true
        };
        tray.MouseClick += (_, _) => RestoreFromTray();
        return tray;
    }

    private static System.Drawing.Icon CreateTrayGlyph()
    {
        using var bitmap = new Bitmap(16, 16);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(92, 22, 34));
            using var pen = new Pen(Color.FromArgb(212, 175, 55), 2);
            graphics.DrawRectangle(pen, 1, 1, 13, 13);
        }

        return System.Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    // The list is not live while the window is hidden, so reload it on the way back.
    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        RefreshVault();
    }

    public void RefreshVault()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshArchives);
            return;
        }

        RefreshArchives();
    }

    private FileSystemWatcher CreateLibraryWatcher()
    {
        var watcher = new FileSystemWatcher(_paths.LibrariesRoot)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite
        };
        watcher.Created += OnLibraryChanged;
        watcher.Deleted += OnLibraryChanged;
        watcher.Changed += OnLibraryChanged;
        watcher.Renamed += OnLibraryRenamed;
        watcher.Error += OnLibraryWatchError;
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void OnLibraryChanged(object sender, FileSystemEventArgs e)
    {
        if (IsVaultChange(e.FullPath))
        {
            QueueRefresh();
        }
    }

    private void OnLibraryRenamed(object sender, RenamedEventArgs e)
    {
        if (IsVaultChange(e.FullPath) || IsVaultChange(e.OldFullPath))
        {
            QueueRefresh();
        }
    }

    private void OnLibraryWatchError(object sender, ErrorEventArgs e)
    {
        QueueRefresh();
    }

    // config.json and watcher.log are not vault folders. Ignore them so a log write does not rebuild the list.
    private bool IsVaultChange(string fullPath)
    {
        var root = Path.GetFullPath(_paths.LibrariesRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var path = Path.GetFullPath(fullPath);
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = path[root.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (relative.Length == 0)
        {
            return true;
        }

        var top = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return !top.Equals("config.json", StringComparison.OrdinalIgnoreCase)
            && !top.Equals("watcher.log", StringComparison.OrdinalIgnoreCase);
    }

    // FileSystemWatcher can fire many times for one copy. Keep a single UI refresh queued.
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            RefreshArchives();
        });
    }

    private void LoadToggle()
    {
        _loadingToggle = true;
        RunAtStartupToggle.IsChecked = WatcherConfig.LoadOrCreate(_paths.ConfigPath).IsOn;
        _loadingToggle = false;
    }

    private void RefreshArchives()
    {
        Directory.CreateDirectory(_paths.LibrariesRoot);
        var selected = (ArchiveList.SelectedItem as ArchiveRow)?.Name;
        List<ArchiveRow> rows;
        try
        {
            rows = Directory.GetDirectories(_paths.LibrariesRoot)
                .Select(TryCreateRow)
                .Where(row => row is not null)
                .Cast<ArchiveRow>()
                .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        ArchiveList.ItemsSource = rows;
        if (selected is not null)
        {
            ArchiveList.SelectedItem = rows.FirstOrDefault(row => row.Name == selected);
        }

        AddStickersButton.IsEnabled = ArchiveList.SelectedItem is not null;
    }

    // One pass at startup. Copies missing Textures PNGs into the WorkingFolder with the newest DateTime only.
    private void SyncLiveTexturesIfPaintIsRunning()
    {
        var paint = Process.GetProcessesByName("PaintStudio.View");
        try
        {
            if (paint.Length == 0)
            {
                return;
            }
        }
        finally
        {
            foreach (var process in paint)
            {
                process.Dispose();
            }
        }

        if (!File.Exists(_paths.ProjectsJsonPath) || !Directory.Exists(LibraryPaths.DefaultTexturesDirectory))
        {
            return;
        }

        List<ProjectNameLine> entries;
        try
        {
            using var stream = new FileStream(_paths.ProjectsJsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            entries = JsonSerializer.Deserialize<List<ProjectNameLine>>(stream) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        ProjectNameLine? opened = null;
        foreach (var entry in entries)
        {
            // Same rule as ProjectsWatcher: Checkpoint lines are saves, not the open project.
            if (!ProjectsWatcher.IsWorkingFolder(entry.Path))
            {
                continue;
            }

            var name = entry.Name?.Trim() ?? "";
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                continue;
            }

            if (opened is null || entry.Stamp >= opened.Stamp)
            {
                opened = entry;
            }
        }

        if (opened?.Name is null)
        {
            return;
        }

        string[] textures;
        try
        {
            textures = Directory.GetFiles(LibraryPaths.DefaultTexturesDirectory, "*.png");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var destinationFolder = Path.Combine(_paths.LibrariesRoot, opened.Name.Trim());
        var copied = false;
        foreach (var source in textures)
        {
            var destination = Path.Combine(destinationFolder, Path.GetFileName(source));
            if (File.Exists(destination))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(destinationFolder);
                File.Copy(source, destination, overwrite: false);
                copied = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (copied)
        {
            RefreshArchives();
        }
    }

    private void ArchiveList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        AddStickersButton.IsEnabled = ArchiveList.SelectedItem is not null;
    }

    private void RunAtStartupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingToggle)
        {
            return;
        }

        var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
        config.Toggle = RunAtStartupToggle.IsChecked == true ? "on" : "off";
        WatcherConfig.Save(_paths.ConfigPath, config);
    }

    private void NewArchive_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NewArchiveWindow(NewArchiveWarning) { Owner = this };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ArchiveName))
        {
            return;
        }

        var name = dialog.ArchiveName.Trim();
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            System.Windows.MessageBox.Show(this, "That folder name is not allowed.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Directory.CreateDirectory(Path.Combine(_paths.LibrariesRoot, name));
        RefreshArchives();
        ArchiveList.SelectedItem = (ArchiveList.ItemsSource as IEnumerable<ArchiveRow>)?.FirstOrDefault(row => row.Name == name);
    }

    private void AddStickers_Click(object sender, RoutedEventArgs e)
    {
        if (ArchiveList.SelectedItem is not ArchiveRow row)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add stickers",
            Filter = "PNG images (*.png)|*.png",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        foreach (var source in dialog.FileNames)
        {
            if (!source.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var destination = Path.Combine(row.FullPath, Path.GetFileName(source));
            File.Copy(source, destination, overwrite: true);
        }

        RefreshArchives();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            this,
            "Delete every archive folder in StickerLibraries? config.json and watcher.log are kept. This cannot be undone.",
            "Clear All (Beta)",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        foreach (var folder in Directory.GetDirectories(_paths.LibrariesRoot))
        {
            Directory.Delete(folder, recursive: true);
        }

        RefreshArchives();
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetUninstaller(out var fileName, out var arguments))
        {
            System.Windows.MessageBox.Show(
                this,
                "Uninstall is only available for the installed version.",
                "Uninstall",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            this,
            "Uninstall Paint 3D Sticker Autoloader? StickerLibraries is kept. Windows will ask for permission.",
            "Uninstall",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        });
    }

    private static bool TryGetUninstaller(out string fileName, out string arguments)
    {
        fileName = "";
        arguments = "";
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = baseKey.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B7E3A1C2-4F58-4D1A-9C0E-6A2B8F0D11E5}_is1");
            var quiet = key?.GetValue("QuietUninstallString") as string;
            var command = string.IsNullOrWhiteSpace(quiet) ? key?.GetValue("UninstallString") as string : quiet;
            if (string.IsNullOrWhiteSpace(command) || !TrySplitCommand(command, out fileName, out arguments))
            {
                continue;
            }

            if (!arguments.Contains("/SILENT", StringComparison.OrdinalIgnoreCase))
            {
                arguments = string.IsNullOrWhiteSpace(arguments) ? "/SILENT" : arguments + " /SILENT";
            }

            return File.Exists(fileName);
        }

        return false;
    }

    private static bool TrySplitCommand(string command, out string fileName, out string arguments)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end > 1)
            {
                fileName = command[1..end];
                arguments = command[(end + 1)..].Trim();
                return fileName.Length > 0;
            }
        }

        fileName = command;
        arguments = "";
        return fileName.Length > 0;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.MessageBox.Show(
            this,
            "Paint 3D Sticker Autoloader 0.1.0\n\nhttps://github.com/sponsors/JASYTIONLINE",
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ConfirmShutdown();
    }

    // X and Alt+F4 hide the window. Shutdown happens only after Exit is confirmed.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_exitConfirmed)
        {
            StopLibraryWatcher();
            RemoveTray();
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
        _tray.Visible = true;
    }

    private void ConfirmShutdown()
    {
        var answer = System.Windows.MessageBox.Show(this, ExitWarning, Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        _exitConfirmed = true;
        StopLibraryWatcher();
        RemoveTray();
        System.Windows.Application.Current.Shutdown();
    }

    private void StopLibraryWatcher()
    {
        if (_libraryWatcherStopped)
        {
            return;
        }

        _libraryWatcherStopped = true;
        _libraryWatcher.EnableRaisingEvents = false;
        _libraryWatcher.Dispose();
    }

    private static ArchiveRow? TryCreateRow(string path)
    {
        try
        {
            return Directory.Exists(path) ? new ArchiveRow(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void RemoveTray()
    {
        if (_trayRemoved)
        {
            return;
        }

        _trayRemoved = true;
        _tray.Visible = false;
        _tray.Dispose();
    }

    // PNG count is top-level files only, matching what StickerFlow loads.
    private sealed class ArchiveRow
    {
        public ArchiveRow(string fullPath)
        {
            FullPath = fullPath;
            Name = Path.GetFileName(fullPath);
            var count = Directory.EnumerateFiles(fullPath, "*.png").Count();
            PngCountLabel = count == 1 ? "1 PNG" : $"{count} PNGs";
        }

        public string FullPath { get; }

        public string Name { get; }

        public string PngCountLabel { get; }
    }

    private sealed class ProjectNameLine
    {
        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("Path")]
        public string? Path { get; set; }

        [JsonPropertyName("DateTime")]
        public double Stamp { get; set; }
    }
}
