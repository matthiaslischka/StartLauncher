using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using StartLauncher.App.ViewModels;
using StartLauncher.App.Views;
using StartLauncher.Core.Library;
using StartLauncher.Core.Settings;

namespace StartLauncher.App.Services;

/// <summary>The WPF implementation of <see cref="IUiServices"/>: modal dialogs owned by the active window.</summary>
public sealed class WpfUiServices : IUiServices
{
    private readonly Application _app;

    public WpfUiServices(Application app) => _app = app;

    private Window? Owner
        => _app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? _app.MainWindow;

    private T Prepare<T>(T window) where T : Window
    {
        var owner = Owner;
        if (owner is not null && !ReferenceEquals(owner, window) && owner.IsVisible)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return window;
    }

    public bool Confirm(string title, string message, string confirmText, string cancelText = "Cancel")
    {
        var dialog = Prepare(new ChoiceWindow(title, message, null, new[] { confirmText }, 0, cancelText, MessageKind.Warning));
        return dialog.ShowDialog() == true && dialog.ChosenIndex == 0;
    }

    public int? Choose(string title, string message, IReadOnlyList<string> options, int defaultIndex = 0)
    {
        var dialog = Prepare(new ChoiceWindow(title, message, null, options, defaultIndex, "Cancel", MessageKind.Info));
        return dialog.ShowDialog() == true ? dialog.ChosenIndex : null;
    }

    public string? AskText(string title, string message, string label, string initial, Func<string, string?> validate, string okText)
    {
        var dialog = Prepare(new TextInputWindow(title, message, label, initial, validate, okText));
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, string? details = null)
    {
        var dialog = Prepare(new ChoiceWindow(title, message, details, new[] { "OK" }, 0, null, kind));
        dialog.ShowDialog();
    }

    public string? PickOpenFile(string title, string filter, string? initialFile = null)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        SetInitial(dialog, initialFile);
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title, Filter = filter, FileName = defaultFileName, OverwritePrompt = true, AddExtension = true, DefaultExt = ".json",
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? PickFolder(string title, string? initialFolder = null)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dialog.InitialDirectory = initialFolder;
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    private static void SetInitial(FileDialog dialog, string? initialFile)
    {
        if (string.IsNullOrWhiteSpace(initialFile)) return;
        try
        {
            if (File.Exists(initialFile))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(initialFile);
                dialog.FileName = Path.GetFileName(initialFile);
            }
            else if (Directory.Exists(initialFile))
            {
                dialog.InitialDirectory = initialFile;
            }
            else if (Path.GetDirectoryName(initialFile) is { } dir && Directory.Exists(dir))
            {
                dialog.InitialDirectory = dir;
            }
        }
        catch (ArgumentException) { }
    }

    public bool ShowEditor(EditorViewModel editor)
    {
        var window = Prepare(new EditorWindow(editor));
        return window.ShowDialog() == true;
    }

    public ConflictDecision AskImportConflict(ImportConflict conflict)
    {
        var vm = new ImportConflictViewModel(conflict);
        var window = Prepare(new ImportConflictWindow(vm));
        return window.ShowDialog() == true
            ? new ConflictDecision(vm.Resolution, vm.ApplyToAll)
            : new ConflictDecision(ConflictResolution.Skip, false);
    }

    public int? PickIconIndex(string exeOrDll)
    {
        var vm = new IconPickerViewModel(exeOrDll);
        var window = Prepare(new IconPickerWindow(vm));
        return window.ShowDialog() == true ? vm.Selected?.Index : null;
    }

    public Core.Templates.ScriptTemplate? PickScriptTemplate()
    {
        var window = Prepare(new TemplatePickerWindow(Core.Templates.ScriptTemplates.All));
        return window.ShowDialog() == true ? window.Selected : null;
    }

    public BackupInfo? PickBackup(IReadOnlyList<BackupInfo> backups)
    {
        var window = Prepare(new BackupPickerWindow(backups.Select(b => new BackupChoice(b)).ToList()));
        return window.ShowDialog() == true ? window.Selected?.Backup : null;
    }

    public void ShowSettings(SettingsViewModel settings)
    {
        var window = Prepare(new SettingsWindow(settings));
        window.ShowDialog();
        settings.Detach();
    }

    public void ApplyTheme(Theme theme) => App.ApplyThemeMode(theme);

    public void OpenWithShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowMessage("Open", $"Could not open {target}: {ex.Message}", MessageKind.Error);
        }
    }

    public void ShowInExplorer(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true })?.Dispose();
                return;
            }
            var dir = Path.GetDirectoryName(file);
            if (dir is not null && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true })?.Dispose();
                return;
            }
            ShowMessage("Open folder", $"The folder {dir} does not exist.", MessageKind.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage("Open folder", ex.Message, MessageKind.Error);
        }
    }
}
