using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StartLauncher.App.Services;

namespace StartLauncher.App.Views;

/// <summary>Message / confirmation / multiple-choice dialog with access-key buttons.</summary>
public partial class ChoiceWindow : Window
{
    public ChoiceWindow(string title, string message, string? details, IReadOnlyList<string> options, int defaultIndex,
        string? cancelText, MessageKind kind)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        if (!string.IsNullOrEmpty(details))
        {
            DetailsBox.Text = details;
            DetailsBox.Visibility = Visibility.Visible;
        }
        IconText.Text = kind switch
        {
            MessageKind.Error => "",   // ErrorBadge
            MessageKind.Warning => "", // Warning
            _ => "",                   // Info
        };
        IconText.SetResourceReference(TextBlock.ForegroundProperty, kind switch
        {
            MessageKind.Error => "SystemFillColorCriticalBrush",
            MessageKind.Warning => "SystemFillColorCautionBrush",
            _ => "AccentFillColorDefaultBrush",
        });

        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = new AccessText { Text = options[i] },
                MinWidth = 96,
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = i == defaultIndex,
                Padding = new Thickness(12, 5, 12, 6),
            };
            AutomationPropertiesHelper.SetName(button, options[i]);
            if (i == defaultIndex) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
            button.Click += (_, _) =>
            {
                ChosenIndex = index;
                DialogResult = true;
            };
            ButtonPanel.Children.Add(button);
            if (i == defaultIndex) Loaded += (_, _) => button.Focus();
        }
        if (cancelText is not null)
        {
            var cancel = new Button
            {
                Content = new AccessText { Text = cancelText },
                MinWidth = 96,
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(12, 5, 12, 6),
            };
            AutomationPropertiesHelper.SetName(cancel, cancelText);
            cancel.Click += (_, _) => DialogResult = false;
            ButtonPanel.Children.Add(cancel);
        }
        // Esc = cancel (or OK for a plain message). Handled here instead of IsCancel to avoid double closing.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            if (cancelText is null && options.Count == 1) ChosenIndex = 0;
            DialogResult = cancelText is null && options.Count == 1;
        };
    }

    public int ChosenIndex { get; private set; } = -1;
}

internal static class AutomationPropertiesHelper
{
    /// <summary>Automation name without the access-key underscore.</summary>
    public static void SetName(DependencyObject element, string text)
        => System.Windows.Automation.AutomationProperties.SetName(element, text.Replace("_", ""));
}
