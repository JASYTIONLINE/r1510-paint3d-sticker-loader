using System.Windows;

namespace Paint3DStickerLoader.Watcher;

// Asks for a vault folder name before any Paint 3D project exists.
public partial class NewArchiveWindow : Window
{
    public NewArchiveWindow(string warning)
    {
        InitializeComponent();
        WarningText.Text = warning;
    }

    public string ArchiveName => NameBox.Text;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
