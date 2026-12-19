using System.Windows;

namespace Paint3DStickerLoader.Watcher;

// Lists vaults named in config.json hidden and restores the checked ones.
public partial class HiddenVaultsWindow : Window
{
    private readonly LibraryPaths _paths;

    public HiddenVaultsWindow(LibraryPaths paths)
    {
        InitializeComponent();
        _paths = paths;
        LoadHidden();
    }

    private void LoadHidden()
    {
        var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
        HiddenList.ItemsSource = config.Hidden
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new HiddenRow(name))
            .ToList();
    }

    private void UnhideSelected_Click(object sender, RoutedEventArgs e)
    {
        var rows = (HiddenList.ItemsSource as IEnumerable<HiddenRow>)?.Where(row => row.IsChecked).ToList() ?? [];
        if (rows.Count == 0)
        {
            System.Windows.MessageBox.Show(this, "Select a hidden vault first.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var config = WatcherConfig.LoadOrCreate(_paths.ConfigPath);
        foreach (var row in rows)
        {
            config.Hidden.RemoveAll(name => name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        }

        WatcherConfig.Save(_paths.ConfigPath, config);
        DialogResult = true;
    }

    private sealed class HiddenRow
    {
        public HiddenRow(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public bool IsChecked { get; set; }
    }
}
