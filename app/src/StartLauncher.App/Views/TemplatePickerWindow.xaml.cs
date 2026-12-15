using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using StartLauncher.Core.Templates;

namespace StartLauncher.App.Views;

/// <summary>Lists the built-in script templates with a description and a preview of the script.</summary>
public partial class TemplatePickerWindow : Window
{
    public TemplatePickerWindow(IReadOnlyList<ScriptTemplate> templates)
    {
        InitializeComponent();
        ((CollectionViewSource)Resources["Grouped"]).Source = templates;
        Loaded += (_, _) =>
        {
            TemplateList.SelectedIndex = 0;
            if (TemplateList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first) first.Focus();
        };
    }

    public ScriptTemplate? Selected => TemplateList.SelectedItem as ScriptTemplate;

    private void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var t = Selected;
        Details.DataContext = t;
        UseButton.IsEnabled = t is not null;
        SettingsText.Text = t is null ? "" : Describe(t);
    }

    private static string Describe(ScriptTemplate t)
    {
        var parts = new List<string> { t.ShellLabel };
        if (t.WorkingDirectory is not null) parts.Add($"Working directory: {t.WorkingDirectory}");
        if (t.Environment is { Count: > 0 } env) parts.Add("Variables: " + string.Join(", ", env.Select(kv => $"{kv.Key}={kv.Value}")));
        if (t.KeepOpen) parts.Add("Window stays open");
        if (t.WindowStyle == Core.Model.WindowStyle.Minimized) parts.Add("Minimized");
        return string.Join("  ·  ", parts);
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not null) DialogResult = true;
    }

    private void TemplateList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Selected is not null) DialogResult = true;
    }
}
