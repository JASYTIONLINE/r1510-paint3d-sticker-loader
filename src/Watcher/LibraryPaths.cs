namespace Paint3DStickerLoader.Watcher;

// Production paths. Sticker archives live outside Paint 3D so a Checkpoint rewrite cannot delete them.
public sealed class LibraryPaths
{
    // One folder per Paint 3D project name. Not inside a Checkpoint or WorkingFolder.
    public const string DefaultLibrariesRoot = @"C:\Users\johnb\AppData\Local\StickerLibraries";

    public const string DefaultProjectsJson =
        @"C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Projects\Projects.json";

    // Paint 3D's shared live sticker folder. Opening a project can wipe these files; the vault is the copy we keep.
    public const string DefaultTexturesDirectory =
        @"C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures";

    public LibraryPaths(string librariesRoot, string projectsJsonPath)
    {
        LibrariesRoot = librariesRoot;
        ProjectsJsonPath = projectsJsonPath;
        ConfigPath = Path.Combine(librariesRoot, "config.json");
        LogPath = Path.Combine(librariesRoot, "watcher.log");
    }

    public string LibrariesRoot { get; }

    public string ProjectsJsonPath { get; }

    public string ConfigPath { get; }

    public string LogPath { get; }

    public static LibraryPaths Production() => new(DefaultLibrariesRoot, DefaultProjectsJson);
}
