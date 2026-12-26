using System.Windows;

namespace Paint3DStickerLoader.Watcher;

// Owns process lifetime: dashboard, Projects.json poll, and the live Textures watcher.
public partial class App : System.Windows.Application
{
    private const string InstanceMutexName = @"Local\Paint3DStickerAutoloader.SingleInstance";
    private const string ActivateEventName = @"Local\Paint3DStickerAutoloader.Activate";

    private ProjectsWatcher? _watcher;
    private TexturesImport? _texturesImport;
    private DashboardWindow? _dashboard;
    private AddStickerPrompt? _addStickerPrompt;
    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateWait;
    private Thread? _activateThread;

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

        if (!TryOwnSingleInstance())
        {
            SignalExistingInstance();
            Shutdown();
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
        StartActivateListener();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateWait?.Cancel();
        _activateEvent?.Set();
        _activateThread?.Join(1000);
        _activateEvent?.Dispose();
        _addStickerPrompt?.Dispose();
        _watcher?.Dispose();
        _texturesImport?.Dispose();
        if (_ownsInstanceMutex)
        {
            _instanceMutex?.ReleaseMutex();
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    // One running copy per Windows session. A second launch exits after waking the first.
    private bool TryOwnSingleInstance()
    {
        _instanceMutex = new Mutex(false, InstanceMutexName);
        try
        {
            _ownsInstanceMutex = _instanceMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _ownsInstanceMutex = true;
        }

        if (!_ownsInstanceMutex)
        {
            return false;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        return true;
    }

    private static void SignalExistingInstance()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var activate = EventWaitHandle.OpenExisting(ActivateEventName);
                activate.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(50);
            }
        }
    }

    private void StartActivateListener()
    {
        _activateWait = new CancellationTokenSource();
        var token = _activateWait.Token;
        _activateThread = new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (_activateEvent is null || !_activateEvent.WaitOne(500))
                    {
                        continue;
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (token.IsCancellationRequested)
                {
                    return;
                }

                Dispatcher.BeginInvoke(() => _dashboard?.BringToFront());
            }
        })
        {
            IsBackground = true,
            Name = "Paint3DStickerAutoloader.Activate"
        };
        _activateThread.Start();
    }
}
