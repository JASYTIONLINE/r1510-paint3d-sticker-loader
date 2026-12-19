using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace Paint3DStickerLoader.Watcher;

// Navigates Paint 3D's sticker file dialog to the vault folder. Project open does not load.
internal sealed class AddStickerPrompt : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private CancellationTokenSource? _cancel;
    private int[]? _dialogId;
    private string? _dialogProjectName;
    private string? _pickVault;
    private string? _pickedFile;
    private string? _dialogFolder;
    private bool _cancelled;
    private bool _promptOpen;
    private bool _loading;
    private bool _disposed;
    private AutomationElement? _hookedDialog;
    private AutomationEventHandler? _openInvoked;
    private AutomationEventHandler? _cancelInvoked;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private HookProc? _mouseProc;
    private HookProc? _keyboardProc;

    public AddStickerPrompt(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_cancel is not null || _disposed)
            {
                return;
            }

            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            _dispatcher.BeginInvoke(InstallInputHooks);
            _ = Task.Run(() => WatchAsync(token));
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
            _cancel?.Cancel();
            _cancel?.Dispose();
            _cancel = null;
            _dispatcher.BeginInvoke(RemoveConfirmHooks);
        }
    }

    private async Task WatchAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                WatchForFileDialog();
            }
            catch (ElementNotAvailableException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                await Task.Delay(300, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // Paint 3D opens this file dialog right after Choose your own sticker is clicked.
    private void WatchForFileDialog()
    {
        var dialog = FindFileDialog();
        if (dialog is null)
        {
            string? vault;
            string? picked;
            string? folder;
            bool cancelled;
            lock (_gate)
            {
                _dialogId = null;
                vault = _pickVault;
                picked = _pickedFile;
                folder = _dialogFolder;
                cancelled = _cancelled;
                _pickVault = null;
                _pickedFile = null;
                _dialogFolder = null;
                _cancelled = false;
            }

            // The dialog closed. Copy only when the user confirmed a real file.
            if (!cancelled)
            {
                CopyPickedFile(vault, ResolvePickedFile(folder, vault, picked));
            }

            return;
        }

        var id = dialog.GetRuntimeId();
        lock (_gate)
        {
            if (_disposed || (_dialogId is not null && id.SequenceEqual(_dialogId)))
            {
                RememberDialogRead(dialog);
                return;
            }

            _dialogId = id;
            _dialogProjectName = ReadFocusedPaintProjectName();
            _cancelled = false;
            var dialogToHook = dialog;
            _dispatcher.BeginInvoke(() => HookDialogButtons(dialogToHook));
            if (_loading || _promptOpen)
            {
                return;
            }

            _promptOpen = true;
        }

        _dispatcher.BeginInvoke(HandlePrompt);
    }

    private void RememberDialogRead(AutomationElement dialog)
    {
        var folder = ReadDialogFolder(dialog);
        var fileName = ReadDialogFileName(dialog);
        var trimmed = fileName?.Trim().Trim('"');
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(folder))
            {
                _dialogFolder = folder;
            }

            if (IsChosenFileName(trimmed))
            {
                _pickedFile = trimmed;
            }
        }
    }

    private static bool IsChosenFileName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (value.Equals("File name:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("File name:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !Directory.Exists(value);
    }

    // Paint 3D's Open dialog is class #32770 owned by PickerHost. Scan every top-level window.
    private static AutomationElement? FindFileDialog()
    {
        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (AutomationElement window in windows)
        {
            if (IsPickerOpenDialog(window))
            {
                return window;
            }

            AutomationElementCollection nested;
            try
            {
                nested = window.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"));
            }
            catch (ElementNotAvailableException)
            {
                continue;
            }

            foreach (AutomationElement dialog in nested)
            {
                if (IsPickerOpenDialog(dialog))
                {
                    return dialog;
                }
            }
        }

        return null;
    }

    private static bool IsPickerOpenDialog(AutomationElement element)
    {
        try
        {
            if (!element.Current.ClassName.Equals("#32770", StringComparison.Ordinal)
                || !element.Current.Name.Equals("Open", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var hwnd = new IntPtr(element.Current.NativeWindowHandle);
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(hwnd, out var processId);
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName.Equals("PickerHost", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private void HandlePrompt()
    {
        try
        {
            // No question. Navigate the Open dialog to the vault folder.
            LoadVault();
        }
        finally
        {
            lock (_gate)
            {
                _promptOpen = false;
            }
        }
    }

    private void LoadVault()
    {
        string? projectName;
        lock (_gate)
        {
            _loading = true;
        }

        try
        {
            // Use the open Paint 3D project name, including Untitled.
            projectName = ReadDialogProjectName();
            if (string.IsNullOrWhiteSpace(projectName))
            {
                return;
            }

            lock (_gate)
            {
                _pickVault = Path.Combine(LibraryPaths.DefaultLibrariesRoot, projectName);
                _pickedFile = null;
                _dialogFolder = null;
            }

            // The user's click already opened Paint 3D's file dialog. Untitled starts in Pictures.
            var flow = new StickerFlow(LibraryPaths.DefaultLibrariesRoot);
            if (IsUntitled(projectName))
            {
                flow.OpenFolder(@"C:\Users\johnb\OneDrive\Pictures");
            }
            else
            {
                flow.OpenMirrorFolder(null, projectName);
            }
        }
        catch (Exception)
        {
            // UI Automation fails when Paint 3D is not ready. Leave the watcher running.
        }
        finally
        {
            lock (_gate)
            {
                _loading = false;
            }
        }
    }

    // Remember the file name at confirm time. The copy waits until the dialog closes.
    private void CaptureConfirm()
    {
        AutomationElement? dialog;
        lock (_gate)
        {
            dialog = _hookedDialog;
            _cancelled = false;
        }

        if (dialog is not null)
        {
            RememberDialogRead(dialog);
        }
    }

    private void CaptureCancel()
    {
        lock (_gate)
        {
            _cancelled = true;
        }
    }

    private void HookDialogButtons(AutomationElement dialog)
    {
        RemoveOpenButtonHook();
        _hookedDialog = dialog;
        var open = FindDialogButton(dialog, "1", "Open");
        if (open is not null)
        {
            _openInvoked = (_, _) => CaptureConfirm();
            Automation.AddAutomationEventHandler(InvokePattern.InvokedEvent, open, TreeScope.Element, _openInvoked);
        }

        var cancel = FindDialogButton(dialog, "2", "Cancel");
        if (cancel is not null)
        {
            _cancelInvoked = (_, _) => CaptureCancel();
            Automation.AddAutomationEventHandler(InvokePattern.InvokedEvent, cancel, TreeScope.Element, _cancelInvoked);
        }
    }

    private static AutomationElement? FindDialogButton(AutomationElement dialog, string automationId, string name)
    {
        foreach (AutomationElement node in dialog.FindAll(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, automationId),
                new PropertyCondition(AutomationElement.NameProperty, name))))
        {
            if (node.TryGetCurrentPattern(InvokePattern.Pattern, out _))
            {
                return node;
            }
        }

        return null;
    }

    private void InstallInputHooks()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            return;
        }

        _mouseProc = MouseHook;
        _keyboardProc = KeyboardHook;
        _mouseHook = SetWindowsHookEx(14, _mouseProc, IntPtr.Zero, 0);
        _keyboardHook = SetWindowsHookEx(13, _keyboardProc, IntPtr.Zero, 0);
    }

    private void RemoveConfirmHooks()
    {
        RemoveOpenButtonHook();
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
    }

    private void RemoveOpenButtonHook()
    {
        if (_hookedDialog is not null)
        {
            try
            {
                if (_openInvoked is not null)
                {
                    var open = FindDialogButton(_hookedDialog, "1", "Open");
                    if (open is not null)
                    {
                        Automation.RemoveAutomationEventHandler(InvokePattern.InvokedEvent, open, _openInvoked);
                    }
                }

                if (_cancelInvoked is not null)
                {
                    var cancel = FindDialogButton(_hookedDialog, "2", "Cancel");
                    if (cancel is not null)
                    {
                        Automation.RemoveAutomationEventHandler(InvokePattern.InvokedEvent, cancel, _cancelInvoked);
                    }
                }
            }
            catch (ElementNotAvailableException)
            {
            }
        }

        _hookedDialog = null;
        _openInvoked = null;
        _cancelInvoked = null;
    }

    private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Observe only. Paint 3D still receives the double-click.
        if (code >= 0 && wParam == (IntPtr)0x0203 && ClickIsOnDialog(lParam))
        {
            CaptureConfirm();
        }

        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Observe only. Paint 3D still receives Enter.
        if (code >= 0 && wParam == (IntPtr)0x0100 && DialogHasFocus())
        {
            var key = Marshal.ReadInt32(lParam);
            if (key == 0x1B)
            {
                CaptureCancel();
            }
            else if (key == 0x0D)
            {
                if (CancelHasFocus())
                {
                    CaptureCancel();
                }
                else
                {
                    CaptureConfirm();
                }
            }
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private bool ClickIsOnDialog(IntPtr lParam)
    {
        var dialog = DialogHandle();
        if (dialog == IntPtr.Zero)
        {
            return false;
        }

        var point = Marshal.PtrToStructure<MousePoint>(lParam);
        var hit = WindowFromPoint(point);
        return hit == dialog || IsChild(dialog, hit);
    }

    private bool DialogHasFocus()
    {
        var dialog = DialogHandle();
        if (dialog == IntPtr.Zero)
        {
            return false;
        }

        var foreground = GetForegroundWindow();
        return foreground == dialog || IsChild(dialog, foreground);
    }

    private static bool CancelHasFocus()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            return focused is not null
                && focused.Current.Name.Equals("Cancel", StringComparison.OrdinalIgnoreCase);
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    private IntPtr DialogHandle()
    {
        try
        {
            return _hookedDialog is null ? IntPtr.Zero : new IntPtr(_hookedDialog.Current.NativeWindowHandle);
        }
        catch (ElementNotAvailableException)
        {
            return IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MousePoint
    {
        public int X;
        public int Y;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int hookId, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(MousePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsChild(IntPtr parent, IntPtr child);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, StringBuilder lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private static string? ReadDialogFolder(AutomationElement dialog)
    {
        foreach (AutomationElement pane in dialog.FindAll(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "1001")))
        {
            var name = pane.Current.Name ?? "";
            const string prefix = "Address: ";
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var folder = name[prefix.Length..].Trim();
                if (Directory.Exists(folder))
                {
                    return folder;
                }
            }
        }

        return null;
    }

    // File name box is AutomationId 1148, class Edit. ValuePattern is often empty, so read the window text.
    private static string? ReadDialogFileName(AutomationElement dialog)
    {
        try
        {
            var edit = dialog.FindFirst(
                TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"),
                    new PropertyCondition(AutomationElement.ClassNameProperty, "Edit")));
            if (edit is null)
            {
                return null;
            }

            if (edit.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject))
            {
                var value = ((ValuePattern)patternObject).Current.Value;
                if (IsChosenFileName(value?.Trim().Trim('"')))
                {
                    return value;
                }
            }

            var hwnd = new IntPtr(edit.Current.NativeWindowHandle);
            if (hwnd != IntPtr.Zero)
            {
                var text = ReadWindowText(hwnd);
                if (IsChosenFileName(text.Trim().Trim('"')))
                {
                    return text;
                }
            }

            var name = edit.Current.Name;
            return IsChosenFileName(name?.Trim().Trim('"')) ? name : null;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static string ReadWindowText(IntPtr hwnd)
    {
        var length = SendMessage(hwnd, 0x000E, IntPtr.Zero, IntPtr.Zero).ToInt32();
        var text = new StringBuilder(Math.Max(length, 0) + 2);
        SendMessage(hwnd, 0x000D, (IntPtr)text.Capacity, text);
        return text.ToString();
    }

    // Resolve the last file name against the dialog's current folder, then the vault.
    private static string? ResolvePickedFile(string? folder, string? vault, string? picked)
    {
        if (!IsChosenFileName(picked) || picked is null)
        {
            return null;
        }

        if (Path.IsPathRooted(picked) && File.Exists(picked))
        {
            return picked;
        }

        foreach (var root in new[] { folder, vault })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var direct = Path.Combine(root, picked);
            if (File.Exists(direct))
            {
                return direct;
            }

            var png = Path.Combine(root, picked + ".png");
            if (File.Exists(png))
            {
                return png;
            }
        }

        return null;
    }

    // Copy the chosen file into this project's vault. Leave it alone if that name is already there.
    private static void CopyPickedFile(string? vault, string? picked)
    {
        if (string.IsNullOrWhiteSpace(vault) || string.IsNullOrWhiteSpace(picked) || !File.Exists(picked))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(vault);
            var destination = Path.Combine(vault, Path.GetFileName(picked));
            if (File.Exists(destination))
            {
                return;
            }

            File.Copy(picked, destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string? ReadDialogProjectName()
    {
        string? fromDialog;
        lock (_gate)
        {
            fromDialog = _dialogProjectName;
        }

        if (!string.IsNullOrWhiteSpace(fromDialog))
        {
            return fromDialog.Trim();
        }

        // Fallback: newest WorkingFolder name, including Untitled.
        var entries = ReadWorkingFolders();
        if (entries is null)
        {
            return null;
        }

        foreach (var entry in entries.OrderByDescending(entry => entry.Stamp))
        {
            var name = entry.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            return name;
        }

        return null;
    }

    private static string? ReadFocusedPaintProjectName()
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

            var name = ProjectNameFromWindow(window);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return null;
    }

    // The frame title is the window identity: "<project> - Paint 3D".
    private static string? ProjectNameFromWindow(AutomationElement window)
    {
        var title = window.Current.Name;
        var marker = title.LastIndexOf("Paint 3D", StringComparison.OrdinalIgnoreCase);
        if (marker <= 0)
        {
            return null;
        }

        var name = title[..marker].Trim().TrimEnd('*', '-', ' ', '\u200e', '\u200f').Trim();
        return name.Length == 0 ? null : name;
    }

    private static bool IsUntitled(string name) =>
        name.Equals("Untitled", StringComparison.OrdinalIgnoreCase);

    private static List<ProjectStamp>? ReadWorkingFolders()
    {
        var path = LibraryPaths.DefaultProjectsJson;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entries = JsonSerializer.Deserialize<List<ProjectStamp>>(stream) ?? [];
            return entries.Where(entry => ProjectsWatcher.IsWorkingFolder(entry.Path)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private sealed class ProjectStamp
    {
        public string? Name { get; set; }

        public string? Path { get; set; }

        [JsonPropertyName("DateTime")]
        public double Stamp { get; set; }
    }
}
