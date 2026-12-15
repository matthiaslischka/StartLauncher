using System.Windows;
using System.Windows.Input;
using StartLauncher.App.ViewModels;

namespace StartLauncher.App.Views;

/// <summary>Icon index picker for "Extract from exe…" (§7.5). Previews load asynchronously.</summary>
public partial class IconPickerWindow : Window
{
    private readonly IconPickerViewModel _vm;

    public IconPickerWindow(IconPickerViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Loaded += async (_, _) =>
        {
            await vm.LoadAsync();
            IconList.Focus();
            if (vm.Selected is not null && IconList.ItemContainerGenerator.ContainerFromItem(vm.Selected) is UIElement item)
                item.Focus();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is null) return;
        DialogResult = true;
    }

    private void IconList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.Selected is not null) DialogResult = true;
    }
}
