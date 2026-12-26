using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Automation;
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
    private readonly System.Windows.Threading.DispatcherTimer _countTimer;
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
        // Re-read each vault folder so counts update when files change inside an existing folder.
        _countTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _countTimer.Tick += (_, _) => RefreshArchives();
        _countTimer.Start();
        LoadToggle();
        RefreshArchives();
        // After the first list load, fill gaps from live Textures if Paint 3D is already open.
        // Watcher-only observes. Startup sync would copy Textures into a vault.
        if (!WatcherConfig.LoadOrCreate(_paths.ConfigPath).WatcherOnly)
        {
            SyncLiveTexturesIfPaintIsRunning();
        }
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

    // A second launch asks the running copy to show this window again.
    public void BringToFront()
    {
        RestoreFromTray();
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
            // Untitled is a real folder, but it is not shown as a vault row. Hidden vaults stay on disk.
            var hidden = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
            rows = Directory.GetDirectories(_paths.LibrariesRoot)
                .Select(TryCreateRow)
                .Where(row => row is not null
                    && !row.Name.Equals("Untitled", StringComparison.OrdinalIgnoreCase)
                    && !hidden.IsHidden(row.Name))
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
            if (name.Length == 0 || name is "." or ".." || name.Equals("Untitled", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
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
    }

    // The radio handles its own click, so select or clear the row here. A second click clears the selection.
    private void ArchiveRadio_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.RadioButton radio || radio.DataContext is not ArchiveRow row)
        {
            return;
        }

        ToggleArchiveSelection(row);
        e.Handled = true;
    }

    // A click on the row toggles the same way as the radio button. The radio marks its own click handled.
    private void ArchiveRow_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (IsVaultActionClick(e.OriginalSource as System.Windows.DependencyObject))
        {
            return;
        }

        if (sender is not System.Windows.FrameworkElement element || element.DataContext is not ArchiveRow row)
        {
            return;
        }

        ToggleArchiveSelection(row);
        e.Handled = true;
    }

    private static bool IsVaultActionClick(System.Windows.DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.RadioButton radio
                && (radio.Content as string is "Hide" or "Delete"))
            {
                return true;
            }

            if (source is System.Windows.Controls.Border border
                && (border.Tag as string is "Hide" or "Delete"))
            {
                return true;
            }

            if (source is System.Windows.Controls.Button button
                && button.Tag as string == "Copy")
            {
                return true;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    // The padded cell is the hit target. The radio keeps its original look.
    private void HideVaultHit_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        HideVault(sender);
        e.Handled = true;
    }

    private void DeleteVaultHit_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        DeleteVault(sender);
        e.Handled = true;
    }

    // Copy the vault folder name so it can be pasted as the Paint 3D project name.
    private void CopyVaultName_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.FrameworkElement element || element.DataContext is not ArchiveRow row)
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(row.Name);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            System.Windows.MessageBox.Show(this, "The vault name could not be copied.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Hide keeps the folder on disk and drops it from the visible list.
    private void HideVault_Click(object sender, RoutedEventArgs e)
    {
        HideVault(sender);
    }

    private void HideVault(object sender)
    {
        if (sender is not System.Windows.FrameworkElement element || element.DataContext is not ArchiveRow row)
        {
            return;
        }

        var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
        if (!config.IsHidden(row.Name))
        {
            config.Hidden.Add(row.Name);
            WatcherConfig.Save(_paths.ConfigPath, config);
        }

        RefreshArchives();
    }

    // Delete removes the folder after a named confirmation. The open Paint 3D project cannot be deleted.
    private void DeleteVault_Click(object sender, RoutedEventArgs e)
    {
        DeleteVault(sender);
    }

    private void DeleteVault(object sender)
    {
        if (sender is not System.Windows.FrameworkElement element || element.DataContext is not ArchiveRow row)
        {
            return;
        }

        var openProject = ReadOpenPaintProjectName();
        if (openProject is not null && openProject.Equals(row.Name, StringComparison.OrdinalIgnoreCase))
        {
            System.Windows.MessageBox.Show(
                this,
                "Cannot delete \"" + row.Name + "\" because it is the currently open Paint 3D project.",
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            RefreshArchives();
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            this,
            "Delete vault \"" + row.Name + "\"? This removes the folder from disk.",
            Title,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            RefreshArchives();
            return;
        }

        try
        {
            if (Directory.Exists(row.FullPath))
            {
                Directory.Delete(row.FullPath, recursive: true);
            }

            var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
            config.Hidden.RemoveAll(name => name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
            WatcherConfig.Save(_paths.ConfigPath, config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Windows.MessageBox.Show(this, "Vault \"" + row.Name + "\" could not be deleted.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        RefreshArchives();
    }

    private void ShowHiddenVaults_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new HiddenVaultsWindow(_paths) { Owner = this };
        dialog.ShowDialog();
        RefreshArchives();
    }

    // The open project is the Paint 3D window title. A closed Paint 3D has no open project.
    private static string? ReadOpenPaintProjectName()
    {
        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (AutomationElement window in windows)
        {
            var title = window.Current.Name ?? "";
            if (!title.Contains("Paint 3D", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Autoloader", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var marker = title.LastIndexOf("Paint 3D", StringComparison.OrdinalIgnoreCase);
            if (marker <= 0)
            {
                continue;
            }

            var name = title[..marker].Trim().TrimEnd('*', '-', ' ', '\u200e', '\u200f').Trim();
            if (name.Length > 0)
            {
                return name;
            }
        }

        return null;
    }

    private void ToggleArchiveSelection(ArchiveRow row)
    {
        if (ArchiveList.SelectedItem is ArchiveRow selected && selected.Name == row.Name)
        {
            ArchiveList.SelectedItem = null;
        }
        else
        {
            ArchiveList.SelectedItem = row;
        }
    }

    private void ArchiveList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject source)
        {
            if (IsVaultActionClick(source))
            {
                return;
            }

            var item = FindArchiveRow(source);
            if (item is not null)
            {
                OpenVault(item);
                return;
            }
        }

        OpenSelectedVault();
    }

    private static ArchiveRow? FindArchiveRow(System.Windows.DependencyObject source)
    {
        while (source is not null)
        {
            if (source is System.Windows.FrameworkElement element && element.DataContext is ArchiveRow row)
            {
                return row;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var row = FindCheckedVault() ?? ArchiveList.SelectedItem as ArchiveRow;
        if (row is null)
        {
            System.Windows.MessageBox.Show(this, "Select a vault first.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        OpenVault(row);
    }

    // The checked radio is the selected vault, even if the list selection was rebuilt.
    private ArchiveRow? FindCheckedVault()
    {
        for (var index = 0; index < ArchiveList.Items.Count; index++)
        {
            if (ArchiveList.ItemContainerGenerator.ContainerFromIndex(index) is not System.Windows.Controls.ListBoxItem item)
            {
                continue;
            }

            var radio = FindRadio(item);
            if (radio?.IsChecked == true && item.DataContext is ArchiveRow row)
            {
                return row;
            }
        }

        return null;
    }

    private static System.Windows.Controls.RadioButton? FindRadio(System.Windows.DependencyObject parent)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is System.Windows.Controls.RadioButton radio)
            {
                return radio;
            }

            var nested = FindRadio(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    // Open the selected vault in File Explorer so the user can manage the files.
    private void OpenSelectedVault()
    {
        var row = FindCheckedVault() ?? ArchiveList.SelectedItem as ArchiveRow;
        if (row is not null)
        {
            OpenVault(row);
        }
    }

    private static void OpenVault(ArchiveRow row)
    {
        if (!Directory.Exists(row.FullPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = row.FullPath,
            UseShellExecute = true
        });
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

    // Launch Paint 3D with no file or project argument.
    private void OpenPaint3D_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindPaint3DExecutable();
        if (exe is null)
        {
            System.Windows.MessageBox.Show(this, "Paint 3D was not found.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(this, "Paint 3D could not be opened.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // WindowsApps cannot be listed, so read the installed package folder from the app model registry.
    private static string? FindPaint3DExecutable()
    {
        const string packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(packages);
            if (key is null)
            {
                return null;
            }

            foreach (var name in key.GetSubKeyNames())
            {
                if (!name.StartsWith("Microsoft.MSPaint_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var package = key.OpenSubKey(name);
                var root = package?.GetValue("PackageRootFolder") as string;
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                var exe = Path.Combine(root, "PaintStudio.View.exe");
                if (File.Exists(exe))
                {
                    return exe;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return null;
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
        System.Windows.MessageBox.Show(
            this,
            "Vault \"" + name + "\" was created. Open or create a Paint 3D project with the exact same name, or the autoloader will not work correctly.",
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void AddStickers_Click(object sender, RoutedEventArgs e)
    {
        if (ArchiveList.SelectedItem is not ArchiveRow row)
        {
            System.Windows.MessageBox.Show(this, "Select a vault first.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // A new unnamed Paint 3D project is titled Untitled. The vault row stays hidden.
        var projectTitle = ReadLatestProjectTitle();
        var startFolder = projectTitle is not null && projectTitle.Equals("Untitled", StringComparison.OrdinalIgnoreCase)
            ? @"C:\Users\johnb\OneDrive\Pictures"
            : row.FullPath;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add stickers",
            Filter = "PNG images (*.png)|*.png",
            Multiselect = true,
            InitialDirectory = startFolder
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

    // Newest WorkingFolder name is the open or most recently opened Paint 3D project.
    private string? ReadLatestProjectTitle()
    {
        if (!File.Exists(_paths.ProjectsJsonPath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(_paths.ProjectsJsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entries = JsonSerializer.Deserialize<List<ProjectNameLine>>(stream) ?? [];
            ProjectNameLine? opened = null;
            foreach (var entry in entries)
            {
                if (!ProjectsWatcher.IsWorkingFolder(entry.Path))
                {
                    continue;
                }

                if (opened is null || entry.Stamp >= opened.Stamp)
                {
                    opened = entry;
                }
            }

            var name = opened?.Name?.Trim();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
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
            "Paint 3D Sticker Autoloader 0.1.1\n\nhttps://github.com/sponsors/JASYTIONLINE",
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ConfirmShutdown();
    }

    // onlinecomputertips.com is a third-party pointer. Yes opens the zip; Cancel stays here.
    private void DownloadPaint3D_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            this,
            "This link downloads a zip file directly from onlinecomputertips.com, a third-party blog that is not affiliated with, verified by, or endorsed by this project or Microsoft. The file is https://onlinecomputertips.com/wp-content/uploads/2026/04/paint3d.zip, reached from the YouTube video How to Add Microsoft Paint 3D Back to Windows 11. This project checked that file on December 18, 2026 at 11:30 PM and it was a genuine Microsoft-signed Paint 3D AppxBundle (version 2024.2405.19017.0) with no bundled extras. That check only covers that moment — the file or page can change at any time and nothing after it is guaranteed. This project does not host, distribute, or verify the Paint 3D file. Do you want to download this version at your own risk?",
            Title,
            System.Windows.MessageBoxButton.YesNoCancel,
            System.Windows.MessageBoxImage.Warning);
        if (answer != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "https://onlinecomputertips.com/wp-content/uploads/2026/04/paint3d.zip",
            UseShellExecute = true
        });
    }

    // Same hide as the X button. The watcher keeps running.
    private void HideToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _tray.Visible = true;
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
        _countTimer.Stop();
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

    // Image count is top-level files only, read directly from the vault folder.
    private sealed class ArchiveRow
    {
        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"
        };

        public ArchiveRow(string fullPath)
        {
            FullPath = fullPath;
            Name = Path.GetFileName(fullPath);
            var count = Directory.EnumerateFiles(fullPath)
                .Count(file => ImageExtensions.Contains(Path.GetExtension(file)));
            PngCountLabel = count == 1 ? "1 image" : $"{count} images";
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
