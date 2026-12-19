using System.Text.Json;

namespace Paint3DStickerLoader.Watcher;

// Console check that a Projects.json change raises ProjectOpened. Uses a temp folder, not Paint 3D.
public static class TestHarness
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "paint3d-sticker-loader-test", Guid.NewGuid().ToString("N"));
        var projectsPath = Path.Combine(root, "Projects.json");
        Directory.CreateDirectory(root);

        try
        {
            WriteProjects(projectsPath, workingStamp: 200);
            using var watcher = new ProjectsWatcher(new LibraryPaths(root, projectsPath), TimeSpan.FromMilliseconds(200));
            ProjectOpenedEventArgs? opened = null;
            var baselineRaised = false;
            var ready = new ManualResetEventSlim(false);

            watcher.ProjectOpened += (_, args) =>
            {
                if (!ready.IsSet)
                {
                    baselineRaised = true;
                }

                opened = args;
            };

            watcher.Start();
            if (!ready.Wait(TimeSpan.FromSeconds(2)))
            {
                ready.Set();
            }

            Thread.Sleep(400);
            if (baselineRaised || opened is not null)
            {
                Console.WriteLine("FAIL: baseline poll raised a project-open event.");
                return 1;
            }

            ready.Set();
            WriteProjects(projectsPath, workingStamp: 300);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (opened is null && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }

            if (opened is null)
            {
                Console.WriteLine("FAIL: no project-open event after Projects.json changed.");
                return 1;
            }

            if (opened.ProjectName != "sprint1-probe" || opened.CheckpointFolderName != "Checkpoint (14)")
            {
                Console.WriteLine($"FAIL: got name=\"{opened.ProjectName}\" checkpoint=\"{opened.CheckpointFolderName}\".");
                return 1;
            }

            var logPath = Path.Combine(root, "watcher.log");
            if (!File.Exists(logPath) || !File.ReadAllText(logPath).Contains("sprint1-probe", StringComparison.Ordinal))
            {
                Console.WriteLine("FAIL: watcher log is missing the project-open line.");
                return 1;
            }

            var configPath = Path.Combine(root, "config.json");
            if (!File.Exists(configPath) || !File.ReadAllText(configPath).Contains("\"toggle\": \"on\"", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("FAIL: default config.json was not created with toggle on.");
                return 1;
            }

            Console.WriteLine($"PASS: detected sprint1-probe / Checkpoint (14). Log: {logPath}");
            return 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private static void WriteProjects(string path, double workingStamp)
    {
        var projects = new object[]
        {
            new
            {
                Id = "{11111111-1111-1111-1111-111111111111}",
                SourceId = "",
                Name = "sprint1-probe",
                DateTime = 100d,
                Path = @"Projects\Checkpoint (14)"
            },
            new
            {
                Id = "{22222222-2222-2222-2222-222222222222}",
                SourceId = "{11111111-1111-1111-1111-111111111111}",
                Name = "sprint1-probe",
                DateTime = workingStamp,
                Path = @"Projects\WorkingFolder (1)"
            }
        };

        var json = JsonSerializer.Serialize(projects);
        File.WriteAllText(path, json);
    }
}
