using System.Windows;
using StartLauncher.App.ViewModels;

namespace StartLauncher.App.Views;

/// <summary>Settings (§10.4).</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
