using System.ComponentModel;
using System.Windows;
using StartLauncher.App.ViewModels;

namespace StartLauncher.App.Views;

/// <summary>The shortcut editor dialog (§10.2).</summary>
public partial class EditorWindow : Window
{
    private readonly EditorViewModel _vm;
    private bool _closingFromViewModel;

    public EditorWindow(EditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.CloseRequested += OnCloseRequested;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void OnCloseRequested(bool saved)
    {
        _closingFromViewModel = true;
        DialogResult = saved;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Do not close while a save is in flight (the result decides whether the dialog closes).
        if (!_closingFromViewModel && _vm.IsSaving) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.CloseRequested -= OnCloseRequested;
        base.OnClosed(e);
    }
}
