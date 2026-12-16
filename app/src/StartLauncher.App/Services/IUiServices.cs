using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;
using StartLauncher.Core.Settings;
using StartLauncher.Core.Templates;

namespace StartLauncher.App.Services;

public enum MessageKind { Info, Warning, Error }

/// <summary>
/// Everything view models need from the UI layer (dialogs, pickers, shell). Implemented by
/// <see cref="WpfUiServices"/>; faked in view-model tests.
/// </summary>
public interface IUiServices
{
    /// <summary>Asks a yes/no question. True = <paramref name="confirmText"/>.</summary>
    bool Confirm(string title, string message, string confirmText, string cancelText = "Cancel");

    /// <summary>Lets the user pick one of <paramref name="options"/>. Null = cancelled.</summary>
    int? Choose(string title, string message, IReadOnlyList<string> options, int defaultIndex = 0);

    void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, string? details = null);

    /// <summary>
    /// Asks for one line of text. <paramref name="validate"/> returns an error message (shown live, OK disabled) or null.
    /// Returns the text, or null if cancelled.
    /// </summary>
    string? AskText(string title, string message, string label, string initial, Func<string, string?> validate, string okText);

    /// <param name="filter">WPF file dialog filter, e.g. "Programs (*.exe)|*.exe".</param>
    string? PickOpenFile(string title, string filter, string? initialFile = null);

    string? PickSaveFile(string title, string filter, string defaultFileName);

    string? PickFolder(string title, string? initialFolder = null);

    /// <summary>Shows the editor modally. True if it saved.</summary>
    bool ShowEditor(EditorViewModel editor);

    /// <summary>Import name conflict (§9.2). Closing the dialog counts as Skip.</summary>
    ConflictDecision AskImportConflict(ImportConflict conflict);

    /// <summary>Icon index picker for an exe/dll. Null = cancelled.</summary>
    int? PickIconIndex(string exeOrDll);

    /// <summary>Script template picker. Null = cancelled.</summary>
    ScriptTemplate? PickScriptTemplate();

    /// <summary>"Restore from backup…" list. Null = cancelled.</summary>
    BackupInfo? PickBackup(IReadOnlyList<BackupInfo> backups);

    void ShowSettings(SettingsViewModel settings);

    void ApplyTheme(Theme theme);

    /// <summary>Opens a URL or file through the shell (only on explicit user request, NFR-06).</summary>
    void OpenWithShell(string target);

    /// <summary>Opens Explorer with <paramref name="file"/> selected (or the folder if the file is missing).</summary>
    void ShowInExplorer(string file);
}
