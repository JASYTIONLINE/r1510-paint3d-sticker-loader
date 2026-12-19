using System.Text.Json;

namespace Paint3DStickerLoader.Watcher;

// config.json toggle and watcherOnly. Off skips project-open vault prepare. watcherOnly logs events and runs no actions.
public sealed class WatcherConfig
{
    public string Toggle { get; set; } = "on";

    public bool WatcherOnly { get; set; }

    public List<string> Hidden { get; set; } = [];

    public bool IsOn => string.Equals(Toggle, "on", StringComparison.OrdinalIgnoreCase);

    public bool IsHidden(string name) =>
        Hidden.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static WatcherConfig LoadOrCreate(string configPath)
    {
        var folder = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        if (!File.Exists(configPath))
        {
            var created = new WatcherConfig { Toggle = "on" };
            Write(configPath, created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(configPath);
            var loaded = JsonSerializer.Deserialize<WatcherConfig>(json, JsonOptions);
            if (loaded is null || string.IsNullOrWhiteSpace(loaded.Toggle))
            {
                loaded = new WatcherConfig { Toggle = "on" };
                Write(configPath, loaded);
            }

            loaded.Hidden ??= [];
            return loaded;
        }
        catch (JsonException)
        {
            var replacement = new WatcherConfig { Toggle = "on" };
            Write(configPath, replacement);
            return replacement;
        }
    }

    public static void Save(string configPath, WatcherConfig config) => Write(configPath, config);

    private static void Write(string configPath, WatcherConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(configPath, json);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };
}
