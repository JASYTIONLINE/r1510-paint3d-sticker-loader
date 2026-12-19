using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Threading;

namespace Paint3DStickerLoader.Watcher;

// Creates the project-named vault folder and drives Paint 3D's Add sticker button for its top-level PNGs.
public sealed class StickerFlow
{
    public const string AddStickerButtonName = "Add sticker";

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
        // Top-level PNGs only. Nested copies, including any old TexturesBackup, are not loaded.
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

        ClickAddSticker();
        GoToMirror(mirror.Path);
        LoadStickers(mirror);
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

    private void LoadStickers(MirrorFolder mirror)
    {
        if (mirror.PngCount == 0)
        {
            System.Windows.MessageBox.Show("0 stickers.", "Paint 3D Sticker Autoloader");
            CloseFileDialog();
            return;
        }

        var files = Directory.EnumerateFiles(mirror.Path, "*.png")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var choice = AskHowToLoad(files.Count);
        if (choice == LoadChoice.Cancel)
        {
            CloseFileDialog();
            return;
        }

        if (choice == LoadChoice.AddAll)
        {
            for (var index = 0; index < files.Count; index++)
            {
                if (index > 0)
                {
                    ClickAddSticker();
                    GoToMirror(mirror.Path);
                }

                SelectFile(index, Path.GetFileName(files[index]));
                SendKeys.SendWait("{ENTER}");
                // Paint 3D accepts one file per Add sticker click, so the next file starts a new dialog.
                Thread.Sleep(600);
            }

            return;
        }

        WaitForSelectionThenEnter();
    }

    private static LoadChoice AskHowToLoad(int count)
    {
        var choice = LoadChoice.Cancel;
        var window = new System.Windows.Window
        {
            Title = "Paint 3D Sticker Autoloader",
            Width = 420,
            Height = 180,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            Topmost = true
        };
        var panel = new StackPanel { Margin = new System.Windows.Thickness(16) };
        var label = count == 1 ? "1 sticker." : $"{count} stickers.";
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 16,
            Margin = new System.Windows.Thickness(0, 0, 0, 16)
        });
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var addAll = new System.Windows.Controls.Button
        {
            Content = "Add all",
            Width = 120,
            Margin = new System.Windows.Thickness(0, 0, 8, 0),
            IsDefault = true
        };
        var selectSome = new System.Windows.Controls.Button { Content = "Select some", Width = 120 };
        addAll.Click += (_, _) =>
        {
            choice = LoadChoice.AddAll;
            window.DialogResult = true;
        };
        selectSome.Click += (_, _) =>
        {
            choice = LoadChoice.SelectSome;
            window.DialogResult = true;
        };
        buttons.Children.Add(addAll);
        buttons.Children.Add(selectSome);
        panel.Children.Add(buttons);
        window.Content = panel;
        window.ShowDialog();
        return choice;
    }

    private static void WaitForSelectionThenEnter()
    {
        var added = false;
        var window = new System.Windows.Window
        {
            Title = "Paint 3D Sticker Autoloader",
            Width = 460,
            Height = 180,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            Topmost = true
        };
        var panel = new StackPanel { Margin = new System.Windows.Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = "Control-click or Shift-click the stickers, then click Add selected.",
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 0, 0, 16)
        });
        var addSelected = new System.Windows.Controls.Button { Content = "Add selected", Width = 140, IsDefault = true };
        addSelected.Click += (_, _) =>
        {
            added = true;
            window.Close();
        };
        panel.Children.Add(addSelected);
        window.Content = panel;

        var frame = new DispatcherFrame();
        window.Closed += (_, _) => frame.Continue = false;
        window.Show();
        Dispatcher.PushFrame(frame);

        if (!added)
        {
            CloseFileDialog();
            return;
        }

        FindFileDialog()?.SetFocus();
        SendKeys.SendWait("{ENTER}");
    }

    private static void ClickAddSticker()
    {
        var paint = FindPaintWindow()
            ?? throw new InvalidOperationException("Paint 3D is not open.");
        var button = paint.FindFirst(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty, AddStickerButtonName)))
            ?? throw new InvalidOperationException($"Could not find the {AddStickerButtonName} button.");

        if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out var patternObject))
        {
            throw new InvalidOperationException($"The {AddStickerButtonName} button cannot be clicked.");
        }

        ((InvokePattern)patternObject).Invoke();
        Thread.Sleep(500);
    }

    private static void GoToMirror(string mirrorPath)
    {
        FindFileDialog()?.SetFocus();
        System.Windows.Clipboard.SetText(mirrorPath);
        SendKeys.SendWait("^l");
        SendKeys.SendWait("^v");
        SendKeys.SendWait("{ENTER}");
        Thread.Sleep(400);
    }

    private static void SelectFile(int index, string fileName)
    {
        var dialog = FindFileDialog();
        dialog?.SetFocus();
        var item = dialog?.FindFirst(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.NameProperty, fileName)));
        if (item != null && item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selected))
        {
            ((SelectionItemPattern)selected).Select();
            return;
        }

        SendKeys.SendWait("{HOME}");
        for (var step = 0; step < index; step++)
        {
            SendKeys.SendWait("{DOWN}");
        }
    }

    private static void CloseFileDialog()
    {
        var dialog = FindFileDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.SetFocus();
        SendKeys.SendWait("{ESC}");
    }

    private static AutomationElement? FindPaintWindow()
    {
        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (AutomationElement window in windows)
        {
            var name = window.Current.Name;
            if (name.Contains("Paint 3D", StringComparison.OrdinalIgnoreCase))
            {
                return window;
            }
        }

        return null;
    }

    private static AutomationElement? FindFileDialog()
    {
        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (AutomationElement window in windows)
        {
            var name = window.Current.Name;
            if (window.Current.ClassName == "#32770" || name.Equals("Open", StringComparison.OrdinalIgnoreCase))
            {
                return window;
            }
        }

        return null;
    }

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

    private enum LoadChoice
    {
        Cancel,
        AddAll,
        SelectSome
    }
}

// CheckpointName holds the project name. The record name is older than the project-name vault rule.
public sealed record MirrorFolder(string CheckpointName, string Path, int PngCount);
