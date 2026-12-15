using System.Windows;
using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;

namespace StartLauncher.App.Views;

/// <summary>One import name conflict (§9.2). Closing the window counts as Skip.</summary>
public partial class ImportConflictWindow : Window
{
    private readonly ImportConflictViewModel _vm;

    public ImportConflictWindow(ImportConflictViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Loaded += (_, _) => SkipButton.Focus();
    }

    private void Finish(ConflictResolution resolution)
    {
        _vm.Resolution = resolution;
        DialogResult = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Finish(ConflictResolution.Skip);
    private void Rename_Click(object sender, RoutedEventArgs e) => Finish(ConflictResolution.Rename);
    private void Replace_Click(object sender, RoutedEventArgs e) => Finish(ConflictResolution.Replace);
}
