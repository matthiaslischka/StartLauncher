using System.Windows;
using System.Windows.Controls;

namespace StartLauncher.App.Views;

/// <summary>Asks for one line of text with live validation (group names, §6.7).</summary>
public partial class TextInputWindow : Window
{
    private readonly Func<string, string?> _validate;
    private bool _touched;

    public TextInputWindow(string title, string message, string label, string initial, Func<string, string?> validate, string okText)
    {
        InitializeComponent();
        _validate = validate;
        Title = title;
        MessageText.Text = message;
        MessageText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        FieldLabel.Content = new AccessText { Text = label };
        System.Windows.Automation.AutomationProperties.SetName(InputBox, label.Replace("_", ""));
        OkButton.Content = new AccessText { Text = okText };
        AutomationPropertiesHelper.SetName(OkButton, okText);
        InputBox.Text = initial;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
        Revalidate();
    }

    public string Value => InputBox.Text;

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _touched = true;
        Revalidate();
    }

    private string? Revalidate()
    {
        var error = _validate(InputBox.Text);
        OkButton.IsEnabled = error is null;
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = error is not null && _touched ? Visibility.Visible : Visibility.Collapsed;
        return error;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        _touched = true;
        if (Revalidate() is not null) return;
        DialogResult = true;
    }
}
