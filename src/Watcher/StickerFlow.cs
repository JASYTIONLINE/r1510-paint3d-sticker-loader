using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Forms;

namespace Paint3DStickerLoader.Watcher;

// Creates the project-named vault folder and opens that folder in Paint 3D's sticker dialog.
public sealed class StickerFlow
{
    private readonly string _librariesRoot;

    public StickerFlow(string librariesRoot)
    {
        _librariesRoot = librariesRoot;
    }

    // Folder name is the project name. A blank name creates nothing. Several checkpoints share this one folder.
    public MirrorFolder? Prepare(string? checkpointFolderName, string? projectName)
    {
        var folderName = projectName?.Trim() ?? "";
        if (folderName.Length == 0
            || folderName is "." or ".."
            || folderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        var mirrorPath = Path.Combine(_librariesRoot, folderName);
        Directory.CreateDirectory(mirrorPath);
        WriteArchive(mirrorPath, folderName, checkpointFolderName);
        // Top-level PNGs only. Nested copies are not counted.
        var pngCount = Directory.EnumerateFiles(mirrorPath, "*.png").Count();
        return new MirrorFolder(folderName, mirrorPath, pngCount);
    }


    public void OpenMirrorFolder(string? checkpointFolderName, string? projectName)
    {
        var mirror = Prepare(checkpointFolderName, projectName);
        if (mirror is null)
        {
            return;
        }

        // Open the vault folder and leave the file choice to the user. Do not delete Textures PNGs.
        AddVaultWithInput(mirror.Path);
    }

    // Navigate the already open sticker dialog to a folder. Used for Untitled, which starts in Pictures.
    public void OpenFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            return;
        }

        AddVaultWithInput(folderPath);
    }

    public static int RunConsoleTest()
    {
        var root = Path.Combine(Path.GetTempPath(), "paint3d-sticker-flow-test", Guid.NewGuid().ToString("N"));
        try
        {
            var flow = new StickerFlow(root);
            if (flow.Prepare("", "") is not null || Directory.Exists(root))
            {
                Console.WriteLine("FAIL: a blank project name created a folder.");
                return 1;
            }

            var created = flow.Prepare("", "Untitled");
            var archivePath = created is null ? "" : Path.Combine(created.Path, "archive.json");
            if (created is null || created.PngCount != 0 || !File.Exists(archivePath))
            {
                Console.WriteLine("FAIL: expected an empty Untitled mirror with archive.json.");
                return 1;
            }

            var firstCheckpoint = flow.Prepare("Checkpoint (14)", "Untitled");
            var secondCheckpoint = flow.Prepare("Checkpoint (2)", "Untitled");
            if (firstCheckpoint is null || secondCheckpoint is null || firstCheckpoint.Path != secondCheckpoint.Path)
            {
                Console.WriteLine("FAIL: checkpoints did not share the Untitled folder.");
                return 1;
            }

            File.WriteAllBytes(Path.Combine(created.Path, "one.png"), [0x89, 0x50, 0x4E, 0x47]);
            File.WriteAllBytes(Path.Combine(created.Path, "skip.txt"), [0x41]);
            var counted = flow.Prepare("Checkpoint (14)", "Untitled");
            if (counted is null || counted.PngCount != 1)
            {
                Console.WriteLine($"FAIL: expected 1 PNG, count={counted?.PngCount}.");
                return 1;
            }

            var archive = File.ReadAllText(archivePath);
            if (!archive.Contains("Untitled", StringComparison.Ordinal)
                || !archive.Contains("Checkpoint (14)", StringComparison.Ordinal)
                || !archive.Contains("Checkpoint (2)", StringComparison.Ordinal))
            {
                Console.WriteLine("FAIL: archive.json is missing the project or its checkpoints.");
                return 1;
            }

            Console.WriteLine($"PASS: {counted.Path} has {counted.PngCount} PNG. Paint 3D was not touched.");
            return 0;
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }


    // Open the vault folder in Paint 3D's Open dialog, then leave the file choice to the user.
    private static void AddVaultWithInput(string vaultPath)
    {
        var dialog = FindFileDialog()
            ?? throw new InvalidOperationException("Paint 3D's Open dialog did not appear.");
        SetVaultPath(dialog, vaultPath);
        dialog.SetFocus();
        SendKeys.SendWait("{ENTER}");
    }

    // Navigation only: set the Open dialog's file name field to the vault folder path.
    private static void SetVaultPath(AutomationElement dialog, string vaultPath)
    {
        AutomationElement? field = null;
        foreach (AutomationElement edit in dialog.FindAll(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
        {
            if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject))
            {
                continue;
            }

            var pattern = (ValuePattern)patternObject;
            if (pattern.Current.IsReadOnly)
            {
                continue;
            }

            field = edit;
            if (edit.Current.Name.Contains("File name", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        if (field is null || !field.TryGetCurrentPattern(ValuePattern.Pattern, out var valueObject))
        {
            throw new InvalidOperationException("ValuePattern is not available on the file name field.");
        }

        ((ValuePattern)valueObject).SetValue(vaultPath);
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

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    // archive.json lists which Checkpoint names have used this project folder. It is not the sticker list.
    private static void WriteArchive(string mirrorPath, string projectName, string? checkpointFolderName)
    {
        var archivePath = Path.Combine(mirrorPath, "archive.json");
        ArchiveFile record;
        if (File.Exists(archivePath))
        {
            try
            {
                record = JsonSerializer.Deserialize<ArchiveFile>(File.ReadAllText(archivePath), ArchiveJsonOptions)
                    ?? new ArchiveFile();
            }
            catch (JsonException)
            {
                record = new ArchiveFile();
            }
        }
        else
        {
            record = new ArchiveFile();
        }

        record.ProjectName = projectName;
        var checkpoint = checkpointFolderName?.Trim() ?? "";
        if (checkpoint.Length > 0
            && !record.Checkpoints.Contains(checkpoint, StringComparer.OrdinalIgnoreCase))
        {
            record.Checkpoints.Add(checkpoint);
        }

        File.WriteAllText(archivePath, JsonSerializer.Serialize(record, ArchiveJsonOptions));
    }

    private static readonly JsonSerializerOptions ArchiveJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed class ArchiveFile
    {
        public string ProjectName { get; set; } = "";

        public List<string> Checkpoints { get; set; } = [];
    }

}

// CheckpointName holds the project name. The record name is older than the project-name vault rule.
public sealed record MirrorFolder(string CheckpointName, string Path, int PngCount);
