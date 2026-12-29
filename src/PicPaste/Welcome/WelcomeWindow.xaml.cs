using System;
using System.Windows;

namespace PicPaste.Welcome;

/// <summary>The one-time welcome screen shown on first run.</summary>
public partial class WelcomeWindow : Window
{
    private readonly Action _openFolder;

    public WelcomeWindow(string hotkey, string libraryFolder, Action openFolder)
    {
        _openFolder = openFolder;
        InitializeComponent();
        PicPaste.Theme.TextScale.Apply(this);   // follow Windows "Text size"
        HotkeyRun.Text = hotkey;
        FolderRun.Text = libraryFolder;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => _openFolder();

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
