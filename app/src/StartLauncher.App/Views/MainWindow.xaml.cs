using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StartLauncher.App.ViewModels;

namespace StartLauncher.App.Views;

/// <summary>Main window (§10.1). Code-behind only wires focus, selection and Ctrl+F.</summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.FocusItemRequested += FocusItem;
        vm.ItemsRebuilt += OnItemsRebuilt;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => ShortcutList.Focus();
        ShortcutList.GotKeyboardFocus += (_, _) => _listHadFocus = true;
        ShortcutList.LostKeyboardFocus += (_, e) =>
        {
            // Rows are recreated after a save: focus then drops to the window or nowhere; keep the flag.
            if (e.NewFocus is DependencyObject d && !ReferenceEquals(d, this) && !ShortcutList.IsAncestorOf(d))
                _listHadFocus = false;
        };
    }

    private bool _listHadFocus;

    private void OnItemsRebuilt()
    {
        RestoreMultiSelection();
        if (!_listHadFocus || !IsActive) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (Keyboard.FocusedElement is DependencyObject d && !ReferenceEquals(d, this) && !ShortcutList.IsAncestorOf(d)
                && !ReferenceEquals(d, ShortcutList)) return; // the user moved on
            FocusSelected();
        }, DispatcherPriority.Background);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ShortcutList.Items.Count > 0)
        {
            if (ShortcutList.SelectedIndex < 0) ShortcutList.SelectedIndex = 0;
            FocusSelected();
            e.Handled = true;
        }
    }

    private void ShortcutList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _vm.SetSelection(ShortcutList.SelectedItems.OfType<ShortcutItemViewModel>());

    /// <summary>
    /// Rows are recreated after every save, so the ListView only keeps the bound SelectedItem.
    /// Re-select the rest so a bulk Disable can be followed by a bulk Enable on the same rows.
    /// </summary>
    private void RestoreMultiSelection()
    {
        var wanted = _vm.Selection.ToList(); // copy: SelectionChanged updates the VM while we sync
        if (wanted.Count <= 1) return;
        foreach (var item in wanted)
            if (!ShortcutList.SelectedItems.Contains(item)) ShortcutList.SelectedItems.Add(item);
    }

    private void ShortcutItem_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindAncestor<CheckBox>(d) is not null) return;
        if (_vm.EditCommand.CanExecute(null)) _vm.EditCommand.Execute(null);
        e.Handled = true;
    }

    private void FocusItem(ShortcutItemViewModel item)
    {
        ShortcutList.SelectedItem = item;
        ShortcutList.ScrollIntoView(item);
        Dispatcher.BeginInvoke(FocusSelected, DispatcherPriority.Background);
    }

    private void FocusSelected()
    {
        if (ShortcutList.SelectedItem is null) return;
        ShortcutList.ScrollIntoView(ShortcutList.SelectedItem);
        if (ShortcutList.ItemContainerGenerator.ContainerFromItem(ShortcutList.SelectedItem) is ListViewItem container)
            container.Focus();
        else
            ShortcutList.Focus();
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T t) return t;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
