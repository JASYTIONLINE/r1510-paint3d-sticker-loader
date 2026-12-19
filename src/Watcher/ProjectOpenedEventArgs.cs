namespace Paint3DStickerLoader.Watcher;

// A WorkingFolder line that appeared or changed. Vault folders use ProjectName, never the Checkpoint name.
public sealed class ProjectOpenedEventArgs : EventArgs
{
    public ProjectOpenedEventArgs(string projectName, string checkpointFolderName, string workingFolderPath)
    {
        ProjectName = projectName;
        CheckpointFolderName = checkpointFolderName;
        WorkingFolderPath = workingFolderPath;
    }

    public string ProjectName { get; }

    public string CheckpointFolderName { get; }

    public string WorkingFolderPath { get; }
}
