using System.Windows;

namespace PicPaste.Welcome;

/// <summary>The one-time welcome screen shown on first run.</summary>
public partial class WelcomeWindow : Window
{
    public WelcomeWindow(string hotkey, string libraryFolder)
    {
        InitializeComponent();
        HotkeyRun.Text = hotkey;
        FolderRun.Text = libraryFolder;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
