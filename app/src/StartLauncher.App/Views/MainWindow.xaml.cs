using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;

namespace StartLauncher.App.Views;

/// <summary>Main window (§10.1). Code-behind wires focus, selection, Ctrl+F, list keys and drag and drop.</summary>
public partial class MainWindow : Window
{
    private const string DragFormat = "StartLauncher.ListRow";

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

    /// <summary>
    /// List keys (§10.1): Alt+↑/↓ move the selected row; on a group header Space/Enter collapse or expand,
    /// ←/→ collapse/expand, F2 renames. F2 on a shortcut edits it.
    /// </summary>
    private void ShortcutList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (alt && key is Key.Up or Key.Down)
        {
            var command = key == Key.Up ? _vm.MoveUpCommand : _vm.MoveDownCommand;
            if (command.CanExecute(null)) command.Execute(null);
            else if (!_vm.CanReorder && _vm.CanEdit) ShowHint("Clear the search to reorder.");
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return;

        if (_vm.SelectedGroup is { } group && ShortcutList.SelectedItems.Count <= 1)
        {
            switch (key)
            {
                case Key.Space:
                case Key.Enter:
                    _vm.ToggleGroupCommand.Execute(group);
                    e.Handled = true;
                    break;
                case Key.Left when !group.IsCollapsed:
                    _vm.SetGroupCollapsed(group.Id, true);
                    e.Handled = true;
                    break;
                case Key.Right when group.IsCollapsed:
                    _vm.SetGroupCollapsed(group.Id, false);
                    e.Handled = true;
                    break;
                case Key.F2:
                    if (_vm.RenameGroupCommand.CanExecute(group)) _vm.RenameGroupCommand.Execute(group);
                    e.Handled = true;
                    break;
            }
            return;
        }
        if (key == Key.F2 && _vm.EditCommand.CanExecute(null))
        {
            _vm.EditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ShowHint(string text) => _vm.ShowInfo(text);

    /// <summary>The toolbar's "Move to group ▾": opens the list of groups (plus "(none)") under the button.</summary>
    private void MoveToGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (MoveToGroupButton.ContextMenu is not { } menu) return;
        if (!_vm.MoveToGroupCommand.CanExecute(_vm.MoveTargets.LastOrDefault()))
        {
            ShowHint("Select one or more shortcuts first.");
            return;
        }
        menu.DataContext = _vm;
        menu.PlacementTarget = MoveToGroupButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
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
        if (e.OriginalSource is DependencyObject d && (FindAncestor<CheckBox>(d) is not null || FindAncestor<Button>(d) is not null)) return;
        if ((sender as ListViewItem)?.DataContext is GroupRowViewModel group)
        {
            if (_vm.RenameGroupCommand.CanExecute(group)) _vm.RenameGroupCommand.Execute(group);
        }
        else if (_vm.EditCommand.CanExecute(null)) _vm.EditCommand.Execute(null);
        e.Handled = true;
    }

    private void FocusItem(ListRowViewModel item)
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

    // ------------------------------------------------------------------ drag and drop (§10.1)

    private Point? _dragStart;
    private ListRowViewModel? _dragRow;
    private DropAdorner? _adorner;

    private void ShortcutList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        _dragRow = null;
        if (e.OriginalSource is not DependencyObject d) return;
        if (FindAncestor<CheckBox>(d) is not null || FindAncestor<Button>(d) is not null || FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(d) is not null) return;
        if (FindAncestor<ListViewItem>(d) is not { DataContext: ListRowViewModel row }) return;
        _dragStart = e.GetPosition(ShortcutList);
        _dragRow = row;
    }

    private void ShortcutList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start || _dragRow is not { } row) return;
        var pos = e.GetPosition(ShortcutList);
        if (Math.Abs(pos.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        if (!_vm.CanReorder)
        {
            if (_vm.CanEdit) ShowHint("Clear the search to reorder or regroup shortcuts.");
            return;
        }
        try
        {
            DragDrop.DoDragDrop(ShortcutList, new DataObject(DragFormat, row), DragDropEffects.Move);
        }
        finally
        {
            RemoveAdorner();
            _dragRow = null;
        }
    }

    /// <summary>Where a drop at the mouse position would go, plus the row and how to draw the indicator.</summary>
    private (LayoutTarget Target, ListViewItem? Container, DropAdorner.Kind Kind)? ResolveDrop(DragEventArgs e, ListRowViewModel dragged)
    {
        var hit = ShortcutList.InputHitTest(e.GetPosition(ShortcutList)) as DependencyObject;
        var container = hit is null ? null : FindAncestor<ListViewItem>(hit);
        if (container?.DataContext is not ListRowViewModel over)
        {
            // Below the last row: the end of the list (top level).
            var last = ShortcutList.Items.Count > 0
                ? ShortcutList.ItemContainerGenerator.ContainerFromIndex(ShortcutList.Items.Count - 1) as ListViewItem
                : null;
            return (new LayoutTarget.End(), last, DropAdorner.Kind.LineBelowTopLevel);
        }
        if (ReferenceEquals(over, dragged)) return null;

        var y = e.GetPosition(container).Y;
        var h = Math.Max(1, container.ActualHeight);
        switch (over)
        {
            case GroupRowViewModel g when dragged is ShortcutItemViewModel:
                // Upper quarter: before the group (top level). Otherwise: into the group (at its end).
                return y < h * 0.25
                    ? (new LayoutTarget.NextToGroup(g.Id, After: false), container, DropAdorner.Kind.LineAbove)
                    : (new LayoutTarget.IntoGroup(g.Id), container, DropAdorner.Kind.Box);
            case GroupRowViewModel g:
                return (new LayoutTarget.NextToGroup(g.Id, After: y >= h / 2), container,
                    y >= h / 2 ? DropAdorner.Kind.LineBelow : DropAdorner.Kind.LineAbove);
            case ShortcutItemViewModel s when s.Id != Guid.Empty:
                var after = y >= h / 2;
                if (dragged is GroupRowViewModel && s.GroupId is { } gid)
                    return (new LayoutTarget.NextToGroup(gid, after), container, after ? DropAdorner.Kind.LineBelow : DropAdorner.Kind.LineAbove);
                // Inside a group the line is indented into the group's box; at the top level it is full width.
                return (new LayoutTarget.NextToShortcut(s.Id, after), container, s.IsGrouped
                    ? (after ? DropAdorner.Kind.LineBelowInGroup : DropAdorner.Kind.LineAboveInGroup)
                    : (after ? DropAdorner.Kind.LineBelow : DropAdorner.Kind.LineAbove));
        }
        return null;
    }

    private void ShortcutList_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        AutoScroll(e);
        if (e.Data.GetData(DragFormat) is not ListRowViewModel dragged || ResolveDrop(e, dragged) is not { } drop)
        {
            e.Effects = DragDropEffects.None;
            RemoveAdorner();
            return;
        }
        e.Effects = DragDropEffects.Move;
        ShowAdorner(drop.Container, drop.Kind);
    }

    private void ShortcutList_DragLeave(object sender, DragEventArgs e)
    {
        var pos = e.GetPosition(ShortcutList);
        if (pos.X < 0 || pos.Y < 0 || pos.X >= ShortcutList.ActualWidth || pos.Y >= ShortcutList.ActualHeight) RemoveAdorner();
    }

    private async void ShortcutList_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        RemoveAdorner();
        if (e.Data.GetData(DragFormat) is not ListRowViewModel dragged || ResolveDrop(e, dragged) is not { } drop) return;
        await _vm.MoveAsync(dragged, drop.Target);
    }

    private void AutoScroll(DragEventArgs e)
    {
        if (FindDescendant<ScrollViewer>(ShortcutList) is not { } sv) return;
        var y = e.GetPosition(ShortcutList).Y;
        const double edge = 28;
        if (y < edge) sv.ScrollToVerticalOffset(sv.VerticalOffset - 1);
        else if (y > ShortcutList.ActualHeight - edge) sv.ScrollToVerticalOffset(sv.VerticalOffset + 1);
    }

    private void ShowAdorner(ListViewItem? container, DropAdorner.Kind kind)
    {
        if (container is null)
        {
            RemoveAdorner();
            return;
        }
        if (_adorner is not null && ReferenceEquals(_adorner.AdornedElement, container))
        {
            _adorner.Set(kind);
            return;
        }
        RemoveAdorner();
        if (AdornerLayer.GetAdornerLayer(container) is not { } layer) return;
        _adorner = new DropAdorner(container, kind, (Brush)FindResource("BrandAccentBrush"));
        layer.Add(_adorner);
    }

    private void RemoveAdorner()
    {
        if (_adorner is null) return;
        AdornerLayer.GetAdornerLayer(_adorner.AdornedElement)?.Remove(_adorner);
        _adorner = null;
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T t) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private static T? FindDescendant<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is T t) return t;
            if (FindDescendant<T>(child) is { } found) return found;
        }
        return null;
    }
}

/// <summary>The drop indicator: a line above/below a row, or a box around a group header ("into this group").</summary>
internal sealed class DropAdorner : Adorner
{
    public enum Kind { LineAbove, LineBelow, LineBelowTopLevel, LineAboveInGroup, LineBelowInGroup, Box }

    /// <summary>Left offset of a line drawn inside a group's box: matches the members' indent.</summary>
    private const double GroupIndent = 30;

    private readonly Pen _pen;
    private Kind _kind;

    public DropAdorner(UIElement adorned, Kind kind, Brush brush) : base(adorned)
    {
        _kind = kind;
        _pen = new Pen(brush, 2.5);
        _pen.Freeze();
        IsHitTestVisible = false;
    }

    public void Set(Kind kind)
    {
        if (_kind == kind) return;
        _kind = kind;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = AdornedElement.RenderSize;
        switch (_kind)
        {
            case Kind.LineAbove:
                dc.DrawLine(_pen, new Point(4, 1), new Point(size.Width - 4, 1));
                break;
            case Kind.LineBelow:
            case Kind.LineBelowTopLevel:
                dc.DrawLine(_pen, new Point(4, size.Height - 1), new Point(size.Width - 4, size.Height - 1));
                break;
            case Kind.LineAboveInGroup:
                DrawInGroupLine(dc, 1, size.Width);
                break;
            case Kind.LineBelowInGroup:
                DrawInGroupLine(dc, size.Height - 1, size.Width);
                break;
            case Kind.Box:
                dc.DrawRoundedRectangle(null, _pen, new Rect(new Point(2, 2), new Size(Math.Max(0, size.Width - 4), Math.Max(0, size.Height - 4))), 6, 6);
                break;
        }
    }

    /// <summary>An indented line with a small dot at its start, so it reads as "into this group".</summary>
    private void DrawInGroupLine(DrawingContext dc, double y, double width)
    {
        dc.DrawLine(_pen, new Point(GroupIndent, y), new Point(width - 10, y));
        dc.DrawEllipse(_pen.Brush, null, new Point(GroupIndent, y), 3.5, 3.5);
    }
}
