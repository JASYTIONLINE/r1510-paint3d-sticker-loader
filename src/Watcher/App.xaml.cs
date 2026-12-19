using System.Windows;

namespace Paint3DStickerLoader.Watcher;

// Owns process lifetime: dashboard, Projects.json poll, and the live Textures watcher.
public partial class App : System.Windows.Application
{
    private ProjectsWatcher? _watcher;
    private TexturesImport? _texturesImport;
    private DashboardWindow? _dashboard;
    private AddStickerPrompt? _addStickerPrompt;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Console tests exit before any Paint 3D paths are touched.

        if (e.Args.Any(arg => arg is "--test-flow"))
        {
            Shutdown(StickerFlow.RunConsoleTest());
            return;
        }

        if (e.Args.Any(arg => arg is "--test" or "-t"))
        {
            var code = TestHarness.Run();
            Shutdown(code);
            return;
        }

        var title = (string)FindResource("AppTitle");
        _dashboard = new DashboardWindow(title, LibraryPaths.Production());
        _watcher = new ProjectsWatcher(LibraryPaths.Production());
        _texturesImport = TexturesImport.Production();
        _texturesImport.StickersCopied += (_, _) =>
        {
            Dispatcher.BeginInvoke(() => _dashboard?.RefreshVault());
        };
        _watcher.ProjectOpened += (_, args) =>
        {
            // Watcher-only logs the open and does not prepare the vault folder.
            if (WatcherConfig.LoadOrCreate(LibraryPaths.Production().ConfigPath).WatcherOnly)
            {
                return;
            }

            _texturesImport?.SetCurrentProject(args.ProjectName);
            // Prepare the vault folder only. Do not clear Textures or load stickers.
            Dispatcher.Invoke(() =>
            {
                try
                {
                    var flow = new StickerFlow(LibraryPaths.DefaultLibrariesRoot);
                    flow.Prepare(args.CheckpointFolderName, args.ProjectName);
                    _dashboard?.RefreshVault();
                }
                catch (Exception)
                {
                    // Keep the watcher running if the vault folder cannot be prepared.
                }
            });
        };
        _watcher.Start();
        _texturesImport.Start();
        if (!WatcherConfig.LoadOrCreate(LibraryPaths.Production().ConfigPath).WatcherOnly)
        {
            _addStickerPrompt = new AddStickerPrompt(Dispatcher);
            _addStickerPrompt.Start();
        }

        _dashboard.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _addStickerPrompt?.Dispose();
        _watcher?.Dispose();
        _texturesImport?.Dispose();
        base.OnExit(e);
    }
}
