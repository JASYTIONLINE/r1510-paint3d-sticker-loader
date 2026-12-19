using System.Windows;

namespace Paint3DStickerLoader.Watcher;

// Owns process lifetime: dashboard, Projects.json poll, and the live Textures watcher.
public partial class App : System.Windows.Application
{
    private ProjectsWatcher? _watcher;
    private TexturesImport? _texturesImport;
    private DashboardWindow? _dashboard;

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
            _texturesImport?.SetCurrentProject(args.ProjectName);
            Dispatcher.Invoke(() =>
            {
                try
                {
                    var flow = new StickerFlow(LibraryPaths.DefaultLibrariesRoot);
                    flow.Prepare(args.CheckpointFolderName, args.ProjectName);
                    _dashboard?.RefreshVault();
                    flow.OpenMirrorFolder(args.CheckpointFolderName, args.ProjectName);
                }
                catch (Exception)
                {
                    // UI Automation fails when Paint 3D is not the foreground app. Keep the watcher running.
                }
            });
        };
        _watcher.Start();
        _texturesImport.Start();
        _dashboard.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _watcher?.Dispose();
        _texturesImport?.Dispose();
        base.OnExit(e);
    }
}
