using System.Windows;
using System.Windows.Input;
using StartLauncher.App.ViewModels;

namespace StartLauncher.App.Views;

/// <summary>"Restore from backup…" (§8.4): lists backups\, newest first.</summary>
public partial class BackupPickerWindow : Window
{
    public BackupPickerWindow(IReadOnlyList<BackupChoice> backups)
    {
        InitializeComponent();
        BackupList.ItemsSource = backups;
        if (backups.Count > 0) BackupList.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            BackupList.Focus();
            if (BackupList.ItemContainerGenerator.ContainerFromIndex(0) is UIElement first) first.Focus();
        };
    }

    public BackupChoice? Selected => BackupList.SelectedItem as BackupChoice;

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not null) DialogResult = true;
    }

    private void BackupList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Selected is not null) DialogResult = true;
    }
}
