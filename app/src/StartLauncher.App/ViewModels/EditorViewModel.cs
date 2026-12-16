using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StartLauncher.App.Services;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Templates;
using StartLauncher.Core.Validation;
using StartLauncher.Windows.Icons;

namespace StartLauncher.App.ViewModels;

public sealed record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A chip in the editor's type picker.</summary>
public sealed record TypeChoice(ShortcutType Value, string Label, string ColorKey)
{
    public string Glyph => TypeGlyphs.For(Value);
    public override string ToString() => Label;
}

/// <summary>One row of the environment-variable grid.</summary>
public sealed partial class EnvironmentVariableRow : ObservableObject
{
    [ObservableProperty] private string _key = "";
    [ObservableProperty] private string _value = "";
}

/// <summary>
/// The shortcut editor (§10.2), shown as a modal dialog. Works on flat fields and builds a <see cref="Shortcut"/>
/// for validation and saving. Unknown JSON properties of the edited shortcut are preserved.
/// </summary>
public sealed partial class EditorViewModel : ObservableObject
{
    public const string CmdHint = "This is the content of a .cmd batch file (use %%i in FOR loops)";
    public const string PowerShellHint = "This is the content of a .ps1 file";
    public const string PathHint = "Tip: use variables such as %USERPROFILE% in paths so a synced library works on all your PCs.";
    public const string EnvironmentNote = "Values are stored as plain text in the library. Do not put passwords or secrets here.";

    private static readonly HashSet<string> InputProperties = new(StringComparer.Ordinal)
    {
        nameof(Name), nameof(Url), nameof(UseCustomBrowser), nameof(BrowserPath), nameof(BrowserArguments),
        nameof(Path), nameof(Arguments), nameof(WorkingDirectory), nameof(WindowStyle), nameof(RunAsAdmin),
        nameof(Shell), nameof(PowerShellEdition), nameof(Content), nameof(KeepOpen), nameof(LoadProfile), nameof(IconPng),
    };

    private readonly Func<IEnumerable<Shortcut>> _library;
    private readonly Func<ShortcutLibrary?>? _layoutLibrary;
    private readonly IUiServices _ui;
    private readonly Func<Shortcut, bool, Task<LibrarySaveResult>> _save;
    private readonly HashSet<string> _touched = new(StringComparer.Ordinal);
    private IReadOnlyCollection<string>? _startEntryNames;
    private Shortcut _template;
    private bool _loading;
    private bool _saveAttempted;

    /// <param name="shortcut">A private copy to edit (a new one from <see cref="ShortcutFactory"/> for New).</param>
    /// <param name="library">The current library shortcuts (for name uniqueness).</param>
    /// <param name="startEntryNames">Other Start entries (for the amber warning); may still be running.</param>
    /// <param name="save">Saves the built shortcut (bool = create) and returns the store result.</param>
    /// <param name="layoutLibrary">The whole library incl. layout; when given, uniqueness is checked on Start Menu names.</param>
    /// <param name="groupName">The group the shortcut is in (null = ungrouped); its name is appended in the Start Menu.</param>
    public EditorViewModel(
        Shortcut shortcut,
        bool isNew,
        Func<IEnumerable<Shortcut>> library,
        Task<IReadOnlyList<string>>? startEntryNames,
        IUiServices ui,
        Func<Shortcut, bool, Task<LibrarySaveResult>> save,
        Func<ShortcutLibrary?>? layoutLibrary = null,
        string? groupName = null)
    {
        _layoutLibrary = layoutLibrary;
        GroupName = string.IsNullOrWhiteSpace(groupName) ? null : groupName.Trim();
        if (shortcut is UnsupportedShortcut) throw new ArgumentException("Unsupported shortcuts cannot be edited.", nameof(shortcut));
        _template = shortcut.Clone();
        IsNew = isNew;
        _library = library;
        _ui = ui;
        _save = save;
        Environment.CollectionChanged += OnEnvironmentCollectionChanged;
        LoadFields(_template);
        Title = isNew ? "New shortcut" : $"Edit '{shortcut.Name}'";

        if (startEntryNames is { IsCompletedSuccessfully: true }) _startEntryNames = startEntryNames.Result.ToList();
        else if (startEntryNames is not null) _ = WaitForStartEntriesAsync(startEntryNames);
        Revalidate();
    }

    private async Task WaitForStartEntriesAsync(Task<IReadOnlyList<string>> task)
    {
        try { _startEntryNames = (await task).ToList(); }
        catch (Exception) { _startEntryNames = null; }
        Revalidate();
    }

    public bool IsNew { get; }
    public string Title { get; }

    /// <summary>The group the shortcut is in, or null.</summary>
    public string? GroupName { get; }

    /// <summary>The name shown in the Start Menu: the name, plus the group name for grouped shortcuts (§6.7).</summary>
    public string StartMenuName
        => string.IsNullOrWhiteSpace(Name) ? "" : ShortcutLibrary.StartMenuName(ShortcutValidator.NormalizeName(Name), GroupName);

    /// <summary>Header line: "Start Menu entry: taskboard oebb (name + group 'oebb')".</summary>
    public string StartMenuText
        => StartMenuName.Length == 0 ? ""
            : GroupName is null ? $"Start Menu entry: {StartMenuName}"
            : $"Start Menu entry: {StartMenuName}  (name + group '{GroupName}')";

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(StartMenuName));
        OnPropertyChanged(nameof(StartMenuText));
    }

    private ValidationResult ValidateShortcut(Shortcut s)
        => _layoutLibrary?.Invoke() is { } lib
            ? ShortcutValidator.Validate(s, lib, GroupName, _startEntryNames)
            : ShortcutValidator.Validate(s, _library(), _startEntryNames);

    /// <summary>Set after a successful save.</summary>
    public Guid? SavedId { get; private set; }

    /// <summary>Asks the view to close (true = saved).</summary>
    public event Action<bool>? CloseRequested;

    // ------------------------------------------------------------------ option lists

    public IReadOnlyList<Option<ShortcutType>> TypeOptions { get; } = new[]
    {
        new Option<ShortcutType>(ShortcutType.Url, "URL"),
        new Option<ShortcutType>(ShortcutType.Application, "Application"),
        new Option<ShortcutType>(ShortcutType.File, "File"),
        new Option<ShortcutType>(ShortcutType.Folder, "Folder"),
        new Option<ShortcutType>(ShortcutType.Script, "Script"),
    };

    /// <summary>The type picker's chips: glyph and palette color per type.</summary>
    public IReadOnlyList<TypeChoice> TypeChoices { get; } = new[]
    {
        new TypeChoice(ShortcutType.Url, "URL", "Url"),
        new TypeChoice(ShortcutType.Application, "Application", "App"),
        new TypeChoice(ShortcutType.File, "File", "File"),
        new TypeChoice(ShortcutType.Folder, "Folder", "Folder"),
        new TypeChoice(ShortcutType.Script, "Script", "Cmd"),
    };

    /// <summary>Palette key of the current type (see BrandPalette), for the header tile.</summary>
    public string ColorKey => SelectedType switch
    {
        ShortcutType.Url => "Url",
        ShortcutType.Application => "App",
        ShortcutType.File => "File",
        ShortcutType.Folder => "Folder",
        ShortcutType.Script => Shell == ScriptShell.PowerShell ? "PowerShell" : "Cmd",
        _ => "Other",
    };

    public IReadOnlyList<Option<ScriptShell>> ShellOptions { get; } = new[]
    {
        new Option<ScriptShell>(ScriptShell.Cmd, "CMD"),
        new Option<ScriptShell>(ScriptShell.PowerShell, "PowerShell"),
    };

    public IReadOnlyList<Option<PowerShellEdition>> EditionOptions { get; } = new[]
    {
        new Option<PowerShellEdition>(Core.Model.PowerShellEdition.Auto, "Auto (pwsh if installed)"),
        new Option<PowerShellEdition>(Core.Model.PowerShellEdition.Pwsh, "pwsh (PowerShell 7)"),
        new Option<PowerShellEdition>(Core.Model.PowerShellEdition.Windows, "Windows PowerShell"),
    };

    public IReadOnlyList<Option<WindowStyle>> WindowStyleOptions { get; } = new[]
    {
        new Option<WindowStyle>(Core.Model.WindowStyle.Normal, "Normal"),
        new Option<WindowStyle>(Core.Model.WindowStyle.Minimized, "Minimized"),
    };

    // ------------------------------------------------------------------ fields

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUrl), nameof(IsApplication), nameof(IsFile), nameof(IsFolder), nameof(IsScript),
        nameof(IsPathType), nameof(IsPowerShell), nameof(PathLabel), nameof(ScriptHint), nameof(DefaultGlyph), nameof(ColorKey),
        nameof(HasArguments), nameof(HasWorkingDirectory), nameof(HasWindowStyle), nameof(HasRunAsAdmin))]
    private ShortcutType _selectedType;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _url = "";
    [ObservableProperty] private bool _useCustomBrowser;
    [ObservableProperty] private string _browserPath = "";
    [ObservableProperty] private string _browserArguments = "";
    [ObservableProperty] private string _path = "";
    [ObservableProperty] private string _arguments = "";
    [ObservableProperty] private string _workingDirectory = "";
    [ObservableProperty] private WindowStyle _windowStyle;
    [ObservableProperty] private bool _runAsAdmin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPowerShell), nameof(ScriptHint), nameof(ColorKey))]
    private ScriptShell _shell;

    [ObservableProperty] private PowerShellEdition _powerShellEdition = Core.Model.PowerShellEdition.Auto;
    [ObservableProperty] private string _content = "";
    [ObservableProperty] private bool _keepOpen;
    [ObservableProperty] private bool _loadProfile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomIcon))]
    private byte[]? _iconPng;

    public ObservableCollection<EnvironmentVariableRow> Environment { get; } = new();

    public bool IsUrl => SelectedType == ShortcutType.Url;
    public bool IsApplication => SelectedType == ShortcutType.Application;
    public bool IsFile => SelectedType == ShortcutType.File;
    public bool IsFolder => SelectedType == ShortcutType.Folder;
    public bool IsScript => SelectedType == ShortcutType.Script;
    public bool IsPathType => IsApplication || IsFile || IsFolder;
    public bool IsPowerShell => IsScript && Shell == ScriptShell.PowerShell;
    public bool HasArguments => IsApplication || IsScript;
    public bool HasWorkingDirectory => IsApplication || IsScript;
    public bool HasWindowStyle => IsApplication || IsScript;
    public bool HasRunAsAdmin => IsApplication || IsScript;
    public bool HasCustomIcon => IconPng is not null;
    public string DefaultGlyph => TypeGlyphs.For(SelectedType);
    public string ScriptHint => Shell == ScriptShell.PowerShell ? PowerShellHint : CmdHint;
    public string PathHintText => PathHint;
    public string EnvironmentNoteText => EnvironmentNote;

    public string PathLabel => SelectedType switch
    {
        ShortcutType.Application => "_Program",
        ShortcutType.File => "_File",
        ShortcutType.Folder => "_Folder",
        _ => "_Path",
    };

    // ------------------------------------------------------------------ validation state

    [ObservableProperty] private string? _nameError;
    [ObservableProperty] private string? _nameWarning;
    [ObservableProperty] private string? _urlError;
    [ObservableProperty] private string? _browserPathError;
    [ObservableProperty] private string? _pathError;
    [ObservableProperty] private string? _environmentError;
    [ObservableProperty] private string? _contentWarning;
    [ObservableProperty] private string? _iconError;
    [ObservableProperty] private string? _saveError;

    /// <summary>Errors exist that are not shown yet (untouched fields of a new shortcut).</summary>
    [ObservableProperty] private string? _hiddenErrorsHint;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _hasErrors;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isSaving;

    [ObservableProperty] private bool _isBusy;

    // ------------------------------------------------------------------ loading / building

    private void LoadFields(Shortcut s)
    {
        _loading = true;
        try
        {
            SelectedType = s.Type;
            Name = s.Name;
            IconPng = s.Icon?.Png;
            Url = ""; UseCustomBrowser = false; BrowserPath = ""; BrowserArguments = "";
            Path = ""; Arguments = ""; WorkingDirectory = ""; WindowStyle = Core.Model.WindowStyle.Normal; RunAsAdmin = false;
            Shell = ScriptShell.Cmd; PowerShellEdition = Core.Model.PowerShellEdition.Auto; Content = "";
            KeepOpen = false; LoadProfile = false;
            Environment.Clear();
            switch (s)
            {
                case UrlShortcut u:
                    Url = u.Url;
                    UseCustomBrowser = u.BrowserPath is not null;
                    BrowserPath = u.BrowserPath ?? "";
                    BrowserArguments = u.BrowserArguments;
                    break;
                case ApplicationShortcut a:
                    Path = a.Path; Arguments = a.Arguments; WorkingDirectory = a.WorkingDirectory ?? "";
                    WindowStyle = a.WindowStyle; RunAsAdmin = a.RunAsAdmin;
                    break;
                case FileShortcut f:
                    Path = f.Path;
                    break;
                case FolderShortcut d:
                    Path = d.Path;
                    break;
                case ScriptShortcut sc:
                    Shell = sc.Shell;
                    PowerShellEdition = sc.PowerShellEdition ?? Core.Model.PowerShellEdition.Auto;
                    Content = sc.Content; Arguments = sc.Arguments; WorkingDirectory = sc.WorkingDirectory ?? "";
                    WindowStyle = sc.WindowStyle; KeepOpen = sc.KeepOpen; RunAsAdmin = sc.RunAsAdmin; LoadProfile = sc.LoadProfile;
                    foreach (var (k, v) in sc.Environment) Environment.Add(NewRow(k, v));
                    break;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private EnvironmentVariableRow NewRow(string key, string value)
    {
        var row = new EnvironmentVariableRow { Key = key, Value = value };
        row.PropertyChanged += (_, _) => { _touched.Add(ShortcutFields.Environment); Revalidate(); };
        return row;
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Builds the shortcut from the fields. Duplicate env keys keep the first value (validation reports them).</summary>
    public Shortcut BuildShortcut()
    {
        var s = _template.Clone();
        s.Name = ShortcutValidator.NormalizeName(Name);
        s.Icon = IconPng is null ? null : new IconData(IconPng);
        switch (s)
        {
            case UrlShortcut u:
                u.Url = Url.Trim();
                u.BrowserPath = UseCustomBrowser ? BrowserPath.Trim() : null;
                u.BrowserArguments = BrowserArguments;
                break;
            case ApplicationShortcut a:
                a.Path = Path.Trim(); a.Arguments = Arguments; a.WorkingDirectory = NullIfBlank(WorkingDirectory);
                a.WindowStyle = WindowStyle; a.RunAsAdmin = RunAsAdmin;
                break;
            case FileShortcut f:
                f.Path = Path.Trim();
                break;
            case FolderShortcut d:
                d.Path = Path.Trim();
                break;
            case ScriptShortcut sc:
                ShortcutFactory.SetShell(sc, Shell);
                sc.PowerShellEdition = Shell == ScriptShell.PowerShell ? PowerShellEdition : null;
                sc.Content = Content; sc.Arguments = Arguments; sc.WorkingDirectory = NullIfBlank(WorkingDirectory);
                sc.WindowStyle = WindowStyle; sc.KeepOpen = KeepOpen; sc.RunAsAdmin = RunAsAdmin;
                sc.LoadProfile = Shell == ScriptShell.PowerShell && LoadProfile;
                var env = new Dictionary<string, string>();
                foreach (var row in Environment)
                    if (!string.IsNullOrWhiteSpace(row.Key)) env.TryAdd(row.Key.Trim(), row.Value ?? "");
                sc.Environment = env;
                break;
        }
        return s;
    }

    partial void OnSelectedTypeChanged(ShortcutType oldValue, ShortcutType newValue)
    {
        if (_loading || oldValue == newValue) return;
        // Keep id/name/enabled/icon and the shared fields (§10.2 "Switching type shows that type's fields").
        var current = BuildShortcutForType(oldValue);
        _template = ShortcutFactory.ChangeType(current, newValue);
        LoadFields(_template);
        Revalidate();
    }

    private Shortcut BuildShortcutForType(ShortcutType type)
    {
        if (_template.Type == type) return BuildShortcut();
        return _template.Clone();
    }

    partial void OnShellChanged(ScriptShell value)
    {
        if (_loading) return;
        if (value == ScriptShell.Cmd) LoadProfile = false;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is null || !InputProperties.Contains(e.PropertyName)) return;
        _touched.Add(e.PropertyName switch
        {
            nameof(Name) => ShortcutFields.Name,
            nameof(Url) => ShortcutFields.Url,
            nameof(BrowserPath) or nameof(UseCustomBrowser) => ShortcutFields.BrowserPath,
            nameof(Path) => ShortcutFields.Path,
            nameof(Content) => ShortcutFields.Content,
            _ => e.PropertyName,
        });
        SaveError = null;
        Revalidate();
    }

    private void OnEnvironmentCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_loading) return;
        _touched.Add(ShortcutFields.Environment);
        Revalidate();
    }

    /// <summary>Live validation (§10.2): errors red, external name conflict amber.</summary>
    public void Revalidate()
    {
        var s = BuildShortcut();
        var result = ValidateShortcut(s);
        var envErrors = IsScript
            ? ShortcutValidator.ValidateEnvironmentKeys(Environment.Select(r => r.Key?.Trim() ?? ""))
            : Array.Empty<string>();

        var showAll = !IsNew || _saveAttempted;
        string? Show(string field, IEnumerable<string> messages)
        {
            var first = messages.FirstOrDefault();
            return first is not null && (showAll || _touched.Contains(field)) ? first : null;
        }

        NameError = Show(ShortcutFields.Name, result.ErrorsFor(ShortcutFields.Name));
        NameWarning = NameError is null ? result.WarningsFor(ShortcutFields.Name).FirstOrDefault() : null;
        UrlError = IsUrl ? Show(ShortcutFields.Url, result.ErrorsFor(ShortcutFields.Url)) : null;
        BrowserPathError = IsUrl ? Show(ShortcutFields.BrowserPath, result.ErrorsFor(ShortcutFields.BrowserPath)) : null;
        PathError = IsPathType ? Show(ShortcutFields.Path, result.ErrorsFor(ShortcutFields.Path)) : null;
        EnvironmentError = envErrors.Count > 0 ? string.Join(" ", envErrors.Distinct()) : null;
        ContentWarning = IsScript ? result.WarningsFor(ShortcutFields.Content).FirstOrDefault() : null;

        var anyErrors = result.Errors.Any(e => e.Field != ShortcutFields.Environment) || envErrors.Count > 0;
        HasErrors = anyErrors;
        var visible = NameError ?? UrlError ?? BrowserPathError ?? PathError ?? EnvironmentError;
        HiddenErrorsHint = anyErrors && visible is null ? "Fill in the required fields to save." : null;
    }

    /// <summary>All current validation errors (for tests and the save summary).</summary>
    public IReadOnlyList<string> CurrentErrors()
    {
        var result = ValidateShortcut(BuildShortcut());
        var list = result.Errors.Where(e => e.Field != ShortcutFields.Environment).Select(e => e.Message).ToList();
        if (IsScript) list.AddRange(ShortcutValidator.ValidateEnvironmentKeys(Environment.Select(r => r.Key?.Trim() ?? "")));
        return list;
    }

    // ------------------------------------------------------------------ commands

    private bool CanSave() => !HasErrors && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        _saveAttempted = true;
        Revalidate();
        if (HasErrors) return;
        IsSaving = true;
        try
        {
            var shortcut = BuildShortcut();
            var result = await _save(shortcut, IsNew);
            if (result.Success)
            {
                SavedId = shortcut.Id;
                CloseRequested?.Invoke(true);
            }
            else
            {
                SaveError = string.Join(" ", result.Errors);
            }
        }
        catch (Exception ex)
        {
            SaveError = ex.Message;
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    /// <summary>"Insert from template…": pick a built-in script template and fill in the fields.</summary>
    [RelayCommand]
    private void InsertTemplate()
    {
        var template = _ui.PickScriptTemplate();
        if (template is not null) ApplyTemplate(template);
    }

    /// <summary>
    /// Fills the script fields from <paramref name="template"/>: shell, content, working directory, environment,
    /// window style, keep open, run as admin. The name is only filled in when it is still empty.
    /// Asks before replacing a script the user already wrote.
    /// </summary>
    public void ApplyTemplate(ScriptTemplate template)
    {
        if (IsScript && !string.IsNullOrWhiteSpace(Content) && Content != template.Content
            && !_ui.Confirm("Use template",
                $"Replace the current script and its settings with \"{template.Title}\"?", "_Replace"))
            return;

        if (SelectedType != ShortcutType.Script) SelectedType = ShortcutType.Script;
        var target = (ScriptShortcut)BuildShortcut();
        template.ApplyTo(target);
        if (string.IsNullOrWhiteSpace(Name)) target.Name = template.SuggestedName;
        _template = target;
        LoadFields(target);
        _touched.Add(ShortcutFields.Name);
        _touched.Add(ShortcutFields.Content);
        _touched.Add(ShortcutFields.Environment);
        Revalidate();
    }

    [RelayCommand]
    private void BrowsePath()
    {
        string? picked = SelectedType switch
        {
            ShortcutType.Application => _ui.PickOpenFile("Choose an application", "Programs (*.exe)|*.exe|All files (*.*)|*.*", Expand(Path)),
            ShortcutType.File => _ui.PickOpenFile("Choose a file", "All files (*.*)|*.*", Expand(Path)),
            ShortcutType.Folder => _ui.PickFolder("Choose a folder", Expand(Path)),
            _ => null,
        };
        if (picked is not null) Path = PathVariables.Contract(picked);
    }

    [RelayCommand]
    private void BrowseWorkingDirectory()
    {
        var picked = _ui.PickFolder("Choose the working directory", Expand(WorkingDirectory));
        if (picked is not null) WorkingDirectory = PathVariables.Contract(picked);
    }

    [RelayCommand]
    private void BrowseBrowser()
    {
        var picked = _ui.PickOpenFile("Choose a browser", "Programs (*.exe)|*.exe", Expand(BrowserPath));
        if (picked is null) return;
        UseCustomBrowser = true;
        BrowserPath = PathVariables.Contract(picked);
    }

    [RelayCommand]
    private async Task ChooseIconFileAsync()
    {
        var file = _ui.PickOpenFile("Choose an icon",
            "Icons and images (*.ico;*.png;*.exe;*.dll)|*.ico;*.png;*.exe;*.dll|All files (*.*)|*.*");
        if (file is null) return;
        await ImportIconAsync(file, 0);
    }

    [RelayCommand]
    private async Task ExtractIconAsync()
    {
        var initial = SelectedType switch
        {
            ShortcutType.Application => Expand(Path),
            ShortcutType.Url when UseCustomBrowser => Expand(BrowserPath),
            _ => null,
        };
        var file = _ui.PickOpenFile("Extract an icon from a program or library",
            "Programs and libraries (*.exe;*.dll)|*.exe;*.dll|All files (*.*)|*.*", initial);
        if (file is null) return;
        var index = _ui.PickIconIndex(file);
        if (index is null) return;
        await ImportIconAsync(file, index.Value);
    }

    private async Task ImportIconAsync(string file, int index)
    {
        IconError = null;
        IsBusy = true;
        try
        {
            IconPng = await Task.Run(() => IconImporter.FromFile(file, index));
        }
        catch (Exception ex)
        {
            IconError = $"The icon could not be loaded: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ResetIcon()
    {
        IconError = null;
        IconPng = null;
    }

    [RelayCommand]
    private void AddEnvironmentVariable() => Environment.Add(NewRow("", ""));

    [RelayCommand]
    private void RemoveEnvironmentVariable(EnvironmentVariableRow? row)
    {
        if (row is not null) Environment.Remove(row);
    }

    private static string? Expand(string? path)
        => string.IsNullOrWhiteSpace(path) ? null : System.Environment.ExpandEnvironmentVariables(path.Trim());
}

/// <summary>Turns picked absolute paths into portable %VAR% paths (§6.3 hint).</summary>
public static class PathVariables
{
    private static readonly string[] Variables = ["LOCALAPPDATA", "APPDATA", "USERPROFILE"];

    public static string Contract(string path)
    {
        foreach (var name in Variables)
        {
            var value = System.Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value)) continue;
            value = value.TrimEnd('\\');
            if (path.Equals(value, StringComparison.OrdinalIgnoreCase)) return $"%{name}%";
            if (path.StartsWith(value + "\\", StringComparison.OrdinalIgnoreCase)) return $"%{name}%" + path[value.Length..];
        }
        return path;
    }
}
