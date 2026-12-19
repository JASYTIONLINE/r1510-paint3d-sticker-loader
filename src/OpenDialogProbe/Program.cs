using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace OpenDialogProbe;

// Read-only probe. Finds Paint 3D's Open dialog, polls the file name box, and reports the close result.
internal static class Program
{
    private static readonly object Gate = new();
    private static string? _lastFileName;
    private static string? _result;
    private static IntPtr _dialogHwnd;
    private static AutomationElement? _dialog;
    private static bool _sawDialog;
    private static bool _buttonsHooked;
    private static readonly HashSet<IntPtr> _reportedDialogs = new();
    private static IntPtr _mouseHook;
    private static IntPtr _keyboardHook;
    private static HookProc? _mouseProc;
    private static HookProc? _keyboardProc;

    [STAThread]
    private static int Main()
    {
        Console.WriteLine("Waiting for Paint 3D's Open dialog. This probe only reads. It does not click or copy.");
        InstallHooks();
        try
        {
            while (true)
            {
                try
                {
                    Pump();
                    var dialog = FindOpenDialog();
                    if (dialog is null)
                    {
                        if (_sawDialog)
                        {
                            try
                            {
                                ReportClose();
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine("Dialog close handling failed: " + ex);
                            }

                            Console.WriteLine("Press any key to close.");
                            Console.ReadKey(true);
                            return 0;
                        }
                    }
                    else
                    {
                        _sawDialog = true;
                        _dialog = dialog;
                        _dialogHwnd = HandleOf(dialog);
                        if (!_buttonsHooked)
                        {
                            HookButtons(dialog);
                            _buttonsHooked = true;
                        }

                        RememberFileName(ReadFileName(dialog));
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Probe error: " + ex);
                }

                Thread.Sleep(300);
            }
        }
        finally
        {
            RemoveHooks();
        }
    }

    private static void ReportClose()
    {
        string? fileName;
        string result;
        lock (Gate)
        {
            fileName = _lastFileName;
            result = _result ?? "unknown";
        }

        Console.WriteLine("Dialog closed.");
        Console.WriteLine("Last file name: " + (string.IsNullOrWhiteSpace(fileName) ? "(none)" : fileName));
        Console.WriteLine("Dialog result: " + result);
    }

    // Scan every top-level desktop window, and each window's descendants, for class #32770.
    private static AutomationElement? FindOpenDialog()
    {
        AutomationElement? chosen = null;
        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (AutomationElement window in windows)
        {
            ConsiderDialog(window, ref chosen);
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
                ConsiderDialog(dialog, ref chosen);
            }
        }

        return chosen;
    }

    private static void ConsiderDialog(AutomationElement element, ref AutomationElement? chosen)
    {
        string className;
        string title;
        IntPtr hwnd;
        try
        {
            className = element.Current.ClassName ?? "";
            title = element.Current.Name ?? "";
            hwnd = HandleOf(element);
        }
        catch (ElementNotAvailableException)
        {
            return;
        }

        if (!className.Equals("#32770", StringComparison.Ordinal))
        {
            return;
        }

        if (hwnd != IntPtr.Zero && _reportedDialogs.Add(hwnd))
        {
            var owner = ProcessNameForWindow(hwnd);
            Console.WriteLine($"Found #32770 title=\"{title}\" class=\"{className}\" process=\"{owner.Process}\" parent=\"{owner.Parent}\"");
        }

        if (chosen is null || title.Equals("Open", StringComparison.OrdinalIgnoreCase))
        {
            chosen = element;
        }
    }

    private static (string Process, string Parent) ProcessNameForWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var processId);
        var processName = ProcessName((int)processId);
        var parentName = "";
        try
        {
            parentName = ParentProcessName((int)processId);
        }
        catch (Exception)
        {
        }

        return (processName, parentName);
    }

    private static string ProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception)
        {
            return processId.ToString();
        }
    }

    private static string ParentProcessName(int processId)
    {
        using var process = Process.GetProcessById(processId);
        var status = NtQueryInformationProcess(process.Handle, 0, out var info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
        if (status != 0)
        {
            return "";
        }

        return ProcessName(info.InheritedFromUniqueProcessId.ToInt32());
    }

    private static void RememberFileName(string? value)
    {
        var trimmed = value?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        lock (Gate)
        {
            if (string.Equals(_lastFileName, trimmed, StringComparison.Ordinal))
            {
                return;
            }

            _lastFileName = trimmed;
        }

        Console.WriteLine("File name: " + trimmed);
    }

    // The file name box is AutomationId 1148. ValuePattern is often empty, so read the window text.
    private static string? ReadFileName(AutomationElement dialog)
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
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            var hwnd = HandleOf(edit);
            if (hwnd != IntPtr.Zero)
            {
                var text = ReadWindowText(hwnd);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }

            return string.IsNullOrWhiteSpace(edit.Current.Name) ? null : edit.Current.Name;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static void HookButtons(AutomationElement dialog)
    {
        TryHookButton(dialog, "1", "Open", "OK");
        TryHookButton(dialog, "2", "Cancel", "cancelled");
    }

    private static void TryHookButton(AutomationElement dialog, string automationId, string name, string result)
    {
        try
        {
            var button = dialog.FindFirst(
                TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, automationId),
                    new PropertyCondition(AutomationElement.NameProperty, name)));
            if (button is null || !button.TryGetCurrentPattern(InvokePattern.Pattern, out _))
            {
                return;
            }

            Automation.AddAutomationEventHandler(
                InvokePattern.InvokedEvent,
                button,
                TreeScope.Element,
                (_, _) => SetResult(result));
        }
        catch (ElementNotAvailableException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static void SetResult(string result)
    {
        lock (Gate)
        {
            _result = result;
        }

        if (_dialog is not null)
        {
            RememberFileName(ReadFileName(_dialog));
        }
    }

    private static void InstallHooks()
    {
        _mouseProc = MouseHook;
        _keyboardProc = KeyboardHook;
        _mouseHook = SetWindowsHookEx(14, _mouseProc, IntPtr.Zero, 0);
        _keyboardHook = SetWindowsHookEx(13, _keyboardProc, IntPtr.Zero, 0);
    }

    private static void RemoveHooks()
    {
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

    private static IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Observe only. Paint 3D still receives the double-click.
        if (code >= 0 && wParam == (IntPtr)0x0203 && ClickIsOnDialog(lParam))
        {
            SetResult("OK");
        }

        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private static IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Observe only. Paint 3D still receives the key.
        if (code >= 0 && wParam == (IntPtr)0x0100 && DialogHasFocus())
        {
            var key = Marshal.ReadInt32(lParam);
            if (key == 0x1B)
            {
                SetResult("cancelled");
            }
            else if (key == 0x0D)
            {
                SetResult(CancelHasFocus() ? "cancelled" : "OK");
            }
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private static bool ClickIsOnDialog(IntPtr lParam)
    {
        if (_dialogHwnd == IntPtr.Zero)
        {
            return false;
        }

        var point = Marshal.PtrToStructure<MousePoint>(lParam);
        var hit = WindowFromPoint(point);
        return hit == _dialogHwnd || IsChild(_dialogHwnd, hit);
    }

    private static bool DialogHasFocus()
    {
        if (_dialogHwnd == IntPtr.Zero)
        {
            return false;
        }

        var foreground = GetForegroundWindow();
        return foreground == _dialogHwnd || IsChild(_dialogHwnd, foreground);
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

    private static IntPtr HandleOf(AutomationElement element)
    {
        try
        {
            return new IntPtr(element.Current.NativeWindowHandle);
        }
        catch (ElementNotAvailableException)
        {
            return IntPtr.Zero;
        }
    }

    private static string ReadWindowText(IntPtr hwnd)
    {
        var length = SendMessage(hwnd, 0x000E, IntPtr.Zero, IntPtr.Zero).ToInt32();
        var text = new StringBuilder(Math.Max(length, 0) + 2);
        SendMessage(hwnd, 0x000D, (IntPtr)text.Capacity, text);
        return text.ToString();
    }

    private static void Pump()
    {
        while (PeekMessage(out var message, IntPtr.Zero, 0, 0, 1))
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MousePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, StringBuilder lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, out ProcessBasicInformation info, int length, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }
}
