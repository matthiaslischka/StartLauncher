using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using StartLauncher.Core.Library;
using StartLauncher.Windows.Icons;

namespace StartLauncher.App.ViewModels;

/// <summary>One icon of an exe/dll in the index picker.</summary>
public sealed record IconChoice(int Index, byte[]? PreviewPng)
{
    public string AutomationName => $"Icon {Index}";
}

/// <summary>"Extract from exe…" (§7.5): previews load in the background (shell32.dll has hundreds of icons).</summary>
public sealed partial class IconPickerViewModel : ObservableObject
{
    public IconPickerViewModel(string file)
    {
        File = file;
    }

    public string File { get; }
    public ObservableCollection<IconChoice> Icons { get; } = new();

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private IconChoice? _selected;

    public async Task LoadAsync()
    {
        try
        {
            var previews = await Task.Run(() => IconImporter.GetPreviewPngs(File, 48));
            for (var i = 0; i < previews.Count; i++) Icons.Add(new IconChoice(i, previews[i]));
            if (Icons.Count == 0) Error = "This file contains no icons.";
            Selected = Icons.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Error = $"The icons could not be read: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}

/// <summary>A backup row for "Restore from backup…" (§8.4).</summary>
public sealed record BackupChoice(BackupInfo Backup)
{
    public string When => Backup.Timestamp?.ToString("g") ?? Backup.FileName;
    public string Size => Backup.Size < 1024 ? $"{Backup.Size} bytes" : $"{Backup.Size / 1024.0:0.#} KB";
    public string FileName => Backup.FileName;
}

/// <summary>Import name conflict (§9.2): Skip / Rename / Replace, with "Apply to all remaining conflicts".</summary>
public sealed partial class ImportConflictViewModel : ObservableObject
{
    public ImportConflictViewModel(ImportConflict conflict)
    {
        Conflict = conflict;
    }

    public ImportConflict Conflict { get; }
    public string Heading => $"Conflict {Conflict.Number} of {Conflict.Total}";
    public string Message => $"A shortcut named '{Conflict.Existing.Name}' already exists.";
    public string IncomingSummary => $"Incoming: {ShortcutItemViewModel.TargetSummary(Conflict.Incoming)}";
    public string ExistingSummary => $"Existing: {ShortcutItemViewModel.TargetSummary(Conflict.Existing)}";
    public string RenameText => $"_Rename to '{Conflict.RenameTo}'";

    [ObservableProperty] private bool _applyToAll;

    public ConflictResolution Resolution { get; set; } = ConflictResolution.Skip;
    public bool ShowApplyToAll => Conflict.Total - Conflict.Number > 0;
}
