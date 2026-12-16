using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StartLauncher.App.Services;
using StartLauncher.Core;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;
using StartLauncher.Core.Templates;
using StartLauncher.Core.Updates;
using StartLauncher.Core.Validation;
using StartLauncher.Windows.Launching;
using StartLauncher.Windows.Regenerator;

namespace StartLauncher.App.ViewModels;

public enum MainViewState { Loading, Ready, Unavailable }

public enum StatusKind { None, Info, Success, Warning, Error }

/// <summary>
/// The main window (§10.1): list, search, actions, status; plus load/save/regenerate orchestration
/// (§7.1, §7.2, §8.2–§8.4) and import/export (§9).
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public const string ReadOnlyBannerText = "This library was created by a newer STARTLAUNCHER. Update to edit.";
    public const string LibraryFileFilter = "STARTLAUNCHER library (*.json)|*.json|All files (*.*)|*.*";

    private readonly AppPaths _paths;
    private readonly SettingsStore _settings;
    private readonly LibraryStore _store;
    private readonly RegenerationService _regeneration;
    private readonly IUiServices _ui;
    private readonly ILibraryWatcher _watcher;
    private readonly SynchronizationContext? _sync;

    private ShortcutLibrary? _library;
    private Dictionary<Guid, List<PlanWarning>> _warnings = new();
    private List<ShortcutItemViewModel> _all = new();
    private readonly HashSet<Guid> _collapsed = new();
    private IReadOnlyList<ShortcutItemViewModel> _selection = Array.Empty<ShortcutItemViewModel>();
    private Task _regenerationTask = Task.CompletedTask;
    private int _regenerationSeq;

    public MainViewModel(
        AppPaths paths,
        SettingsStore settings,
        LibraryStore store,
        RegenerationService regeneration,
        IUiServices ui,
        ILibraryWatcher watcher,
        Task<IReadOnlyList<string>>? startEntryNames)
    {
        _paths = paths;
        _settings = settings;
        _store = store;
        _regeneration = regeneration;
        _ui = ui;
        _watcher = watcher;
        StartEntryNames = startEntryNames ?? Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        _sync = SynchronizationContext.Current;
        _watcher.Changed += OnWatcherChanged;
        _libraryPath = store.LibraryPath;
        foreach (var id in settings.Load().CollapsedGroups) _collapsed.Add(id);
    }

    public AppPaths Paths => _paths;
    public SettingsStore Settings => _settings;
    public IUiServices Ui => _ui;

    /// <summary>Display names of other Start entries (§6.4), enumerated once in the background.</summary>
    public Task<IReadOnlyList<string>> StartEntryNames { get; }

    /// <summary>
    /// The visible rows in layout order (§6.7): group headers and shortcuts. Collapsed groups hide their
    /// shortcuts; a search shows matching shortcuts with their group headers.
    /// </summary>
    public ObservableCollection<ListRowViewModel> Rows { get; } = new();

    /// <summary>The visible shortcut rows (without group headers), in display order.</summary>
    public IReadOnlyList<ShortcutItemViewModel> Items => Rows.OfType<ShortcutItemViewModel>().ToList();

    /// <summary>The visible group header rows.</summary>
    public IReadOnlyList<GroupRowViewModel> GroupRows => Rows.OfType<GroupRowViewModel>().ToList();

    // ------------------------------------------------------------------ state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsReady), nameof(IsUnavailable), nameof(CanEdit), nameof(IsEmpty), nameof(CanReorder))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand), nameof(NewFromTemplateCommand), nameof(ImportCommand), nameof(ExportCommand), nameof(EditCommand),
        nameof(DuplicateCommand), nameof(DeleteCommand), nameof(TestCommand), nameof(ToggleEnabledCommand),
        nameof(NewGroupCommand), nameof(SortAllCommand), nameof(RenameGroupCommand), nameof(DeleteGroupCommand),
        nameof(SortGroupCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(MoveToGroupCommand))]
    private MainViewState _state = MainViewState.Loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanReorder))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand), nameof(NewFromTemplateCommand), nameof(ImportCommand), nameof(EditCommand),
        nameof(DuplicateCommand), nameof(DeleteCommand), nameof(ToggleEnabledCommand),
        nameof(NewGroupCommand), nameof(SortAllCommand), nameof(RenameGroupCommand), nameof(DeleteGroupCommand),
        nameof(SortGroupCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(MoveToGroupCommand))]
    private bool _isReadOnly;

    [ObservableProperty] private string _libraryPath;
    [ObservableProperty] private string _unavailableTitle = "";
    [ObservableProperty] private string _unavailableMessage = "";

    /// <summary>Non-blocking banner: the watcher saw a change it could not read (§8.3).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalError))]
    private string? _externalError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _statusText;

    [ObservableProperty] private StatusKind _statusKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusDetails))]
    private string? _statusDetails;

    [ObservableProperty] private bool _isRegenerating;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReorder))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private string _searchText = "";

    /// <summary>The selected row (shortcut or group header), bound to the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(SelectedItem), nameof(SelectedGroup))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DuplicateCommand), nameof(DeleteCommand),
        nameof(TestCommand), nameof(ToggleEnabledCommand), nameof(RenameGroupCommand), nameof(DeleteGroupCommand),
        nameof(SortGroupCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(MoveToGroupCommand))]
    private ListRowViewModel? _selectedRow;

    /// <summary>The selected shortcut row, or null when nothing or a group header is selected.</summary>
    public ShortcutItemViewModel? SelectedItem
    {
        get => SelectedRow as ShortcutItemViewModel;
        set => SelectedRow = value;
    }

    /// <summary>The selected group header, or null.</summary>
    public GroupRowViewModel? SelectedGroup => SelectedRow as GroupRowViewModel;

    /// <summary>Drag and drop and Alt+↑/↓ work only on the full list, not on search results (§10.1).</summary>
    public bool CanReorder => CanEdit && string.IsNullOrWhiteSpace(SearchText);

    public bool IsLoading => State == MainViewState.Loading;
    public bool IsReady => State == MainViewState.Ready;
    public bool IsUnavailable => State == MainViewState.Unavailable;
    public bool CanEdit => State == MainViewState.Ready && !IsReadOnly;
    public bool HasExternalError => ExternalError is not null;
    public bool HasStatus => !string.IsNullOrEmpty(StatusText);
    public bool HasStatusDetails => !string.IsNullOrEmpty(StatusDetails);
    public string ReadOnlyBanner => ReadOnlyBannerText;
    public int TotalCount => _all.Count;
    public string CountText => _all.Count == 1 ? "1 shortcut" : $"{_all.Count} shortcuts";
    public bool IsEmpty => State == MainViewState.Ready && _all.Count == 0 && !(_library?.Groups.Any() ?? false);
    public bool NoMatches => !IsEmpty && State == MainViewState.Ready && Rows.Count == 0;
    /// <summary>"Disable" when every toggleable target is enabled, otherwise "Enable" (mixed selections enable all).</summary>
    public string ToggleText => ToggleTargets() is { Count: > 0 } t && t.All(i => i.IsEnabled) ? "Disa_ble" : "Ena_ble";

    /// <summary>The rows bulk actions apply to: the multi-selection, or the current row.</summary>
    private List<ShortcutItemViewModel> Targets()
        => _selection.Count > 0 ? _selection.ToList()
            : SelectedItem is { } one ? new List<ShortcutItemViewModel> { one } : new();

    private List<ShortcutItemViewModel> ToggleTargets() => Targets().Where(t => t.CanToggle).ToList();

    /// <summary>Edit, Duplicate and Test need exactly one row.</summary>
    private bool HasSingleSelection => SelectedItem is not null && _selection.Count <= 1;

    /// <summary>The library currently shown (a private copy), or null.</summary>
    public ShortcutLibrary? Library => _library;

    /// <summary>The selected rows (multi-select), maintained by the view.</summary>
    public void SetSelection(IEnumerable<ShortcutItemViewModel> items)
    {
        _selection = items.ToList();
        NotifySelectionDependents();
    }

    private void NotifySelectionDependents()
    {
        OnPropertyChanged(nameof(ToggleText));
        EditCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        TestCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ToggleEnabledCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        MoveToGroupCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<ShortcutItemViewModel> Selection => _selection;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>Raised when a row should get keyboard focus (after New/Duplicate/Edit/moves).</summary>
    public event Action<ListRowViewModel>? FocusItemRequested;

    // ------------------------------------------------------------------ load

    /// <summary>Startup (§7.1 item 1): load off the UI thread, then regenerate in the background.</summary>
    public async Task InitializeAsync()
    {
        State = MainViewState.Loading;
        var result = await Task.Run(_store.Load);
        ApplyLoad(result, startup: true);
    }

    /// <summary>Applies a load result. Only a Loaded library is ever regenerated (§7.2).</summary>
    internal void ApplyLoad(LibraryLoadResult? result, bool startup = false, string? message = null)
    {
        LibraryPath = _store.LibraryPath;
        _watcher.Watch(LibraryPath);
        switch (result)
        {
            case LibraryLoadResult.Loaded loaded:
                ExternalError = null;
                SetLibrary(loaded.Library);
                State = MainViewState.Ready;
                var prefix = message ?? (loaded.CreatedOnFirstRun
                    ? "Welcome! A new, empty library was created. Press Ctrl+N to add your first shortcut."
                    : startup ? null : "Library loaded.");
                StartRegeneration(prefix, Array.Empty<string>());
                break;
            case LibraryLoadResult.NotFound nf:
                SetUnavailable("Library not found", $"No library was found at {nf.LibraryPath}.");
                break;
            case LibraryLoadResult.Unreadable u:
                SetUnavailable("Library unreadable", $"The library at {u.LibraryPath} could not be read: {u.Message}");
                break;
            case LibraryLoadResult.Invalid inv:
                SetUnavailable("Library invalid", $"The library at {inv.LibraryPath} is invalid: {inv.Message}");
                break;
        }
    }

    private void SetUnavailable(string title, string message)
    {
        // §8.4: do not regenerate, do not touch the owned folders.
        _library = null;
        _warnings = new();
        _all = new();
        ApplyFilter();
        UnavailableTitle = title;
        UnavailableMessage = message + " Your Start Menu entries were left untouched.";
        IsReadOnly = false;
        State = MainViewState.Unavailable;
    }

    private void SetLibrary(ShortcutLibrary library)
    {
        _library = library;
        IsReadOnly = library.IsNewerThanApp;
        RebuildItems();
    }

    private void RebuildItems()
    {
        var selectedIds = _selection.Select(s => s.Id).ToHashSet();
        var currentKey = SelectedRow?.Key;
        _all = new List<ShortcutItemViewModel>();
        if (_library is not null)
        {
            var byId = _library.Shortcuts.Where(s => s.Id != Guid.Empty).ToDictionary(s => s.Id);
            ShortcutItemViewModel Row(Shortcut s, GroupNode? g) => new(s.Clone(),
                _warnings.TryGetValue(s.Id, out var w) ? w : (IReadOnlyList<PlanWarning>)Array.Empty<PlanWarning>(),
                g?.Name, g?.Id);
            foreach (var node in _library.Layout)
            {
                if (node is ShortcutNode sn && byId.TryGetValue(sn.ShortcutId, out var s)) _all.Add(Row(s, null));
                else if (node is GroupNode g)
                    foreach (var id in g.ShortcutIds)
                        if (byId.TryGetValue(id, out var m)) _all.Add(Row(m, g));
            }
            // Unreadable entries without an id are not in the layout: show them at the end.
            foreach (var s in _library.Shortcuts.Where(s => s.Id == Guid.Empty)) _all.Add(Row(s, null));
        }
        ApplyFilter();
        if (currentKey is not null)
            SelectedRow = Rows.FirstOrDefault(r => r.Key == currentKey);
        _selection = Items.Where(i => selectedIds.Contains(i.Id)).ToList();
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
        NotifySelectionDependents();
        ItemsRebuilt?.Invoke();
    }

    /// <summary>Raised after the rows were recreated (the view restores keyboard focus).</summary>
    public event Action? ItemsRebuilt;

    /// <summary>Marks where each row sits in its group's box, so the view can draw one panel per group.</summary>
    private void AssignBoxes()
    {
        for (var i = 0; i < Rows.Count; i++)
        {
            var next = i + 1 < Rows.Count ? Rows[i + 1] : null;
            Rows[i].Box = Rows[i] switch
            {
                GroupRowViewModel g => next is ShortcutItemViewModel { GroupId: { } n } && n == g.Id ? BoxPosition.Header : BoxPosition.Closed,
                ShortcutItemViewModel { GroupId: { } gid } => next is ShortcutItemViewModel { GroupId: { } n2 } && n2 == gid ? BoxPosition.Middle : BoxPosition.Last,
                _ => BoxPosition.None,
            };
        }
    }

    private void ApplyFilter()
    {
        var selectedKey = SelectedRow?.Key;
        Rows.Clear();
        var searching = !string.IsNullOrWhiteSpace(SearchText);
        var byGroup = _all.Where(i => i.GroupId is not null).GroupBy(i => i.GroupId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var emittedGroups = new HashSet<Guid>();
        foreach (var node in _library?.Layout ?? new List<LayoutNode>())
        {
            if (node is ShortcutNode sn)
            {
                var item = _all.FirstOrDefault(i => i.Id == sn.ShortcutId && i.GroupId is null);
                if (item is not null && item.Matches(SearchText)) Rows.Add(item);
            }
            else if (node is GroupNode g && emittedGroups.Add(g.Id))
            {
                var members = byGroup.TryGetValue(g.Id, out var list) ? list : new List<ShortcutItemViewModel>();
                var collapsed = _collapsed.Contains(g.Id);
                var header = new GroupRowViewModel(g.Id, g.Name, members.Count, members.Count(m => !m.IsEnabled), collapsed && !searching);
                if (!searching)
                {
                    Rows.Add(header);
                    if (!collapsed) foreach (var m in members) Rows.Add(m);
                    continue;
                }
                // Search: a matching group name shows all its shortcuts; otherwise only the matches.
                var groupMatches = g.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
                var shown = groupMatches ? members : members.Where(m => m.Matches(SearchText)).ToList();
                if (shown.Count == 0 && !groupMatches) continue;
                Rows.Add(header);
                foreach (var m in shown) Rows.Add(m);
            }
        }
        foreach (var item in _all.Where(i => i.Id == Guid.Empty && i.Matches(SearchText))) Rows.Add(item);
        AssignBoxes();
        if (selectedKey is not null) SelectedRow = Rows.FirstOrDefault(r => r.Key == selectedKey);
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(GroupRows));
        OnPropertyChanged(nameof(NoMatches));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(MoveTargets));
    }

    private ListRowViewModel? Find(Guid key) => Rows.FirstOrDefault(i => i.Key == key);

    private void SelectAndFocus(Guid key)
    {
        var row = Find(key);
        if (row is null) return;
        SelectedRow = row;
        FocusItemRequested?.Invoke(row);
    }

    // ------------------------------------------------------------------ regeneration

    /// <summary>
    /// Regenerates from the current library in the background (§7.1) and reports the result in the status
    /// area. Never called for an unavailable library (§7.2).
    /// </summary>
    private void StartRegeneration(string? prefix, IReadOnlyList<string> notices, StatusKind prefixKind = StatusKind.Success)
    {
        if (_library is null) return;
        var library = _library.DeepClone();
        var seq = ++_regenerationSeq;
        IsRegenerating = true;
        if (prefix is not null) SetStatus(StatusKind.Info, Join(prefix, notices));
        _regenerationTask = RunRegenerationAsync(library, seq, prefix, notices, prefixKind);
    }

    private async Task RunRegenerationAsync(ShortcutLibrary library, int seq, string? prefix, IReadOnlyList<string> notices, StatusKind prefixKind)
    {
        RegenerationOutcome? outcome = null;
        string? failure = null;
        try
        {
            outcome = await _regeneration.RegenerateAsync(library);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        if (seq != _regenerationSeq) return; // a newer regeneration supersedes this one
        IsRegenerating = false;
        LastRegeneration = outcome;

        if (outcome is not null)
        {
            var warnings = outcome.Warnings.GroupBy(w => w.ShortcutId).ToDictionary(g => g.Key, g => g.ToList());
            var changed = !SameWarnings(_warnings, warnings);
            _warnings = warnings;
            if (changed) RebuildItems(); // only when markers changed, so keyboard focus stays put
        }
        ReportRegeneration(outcome, failure, prefix, notices, prefixKind);
    }

    private static bool SameWarnings(Dictionary<Guid, List<PlanWarning>> a, Dictionary<Guid, List<PlanWarning>> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (id, list) in a)
        {
            if (!b.TryGetValue(id, out var other)) return false;
            if (!list.Select(w => w.Kind).OrderBy(k => k).SequenceEqual(other.Select(w => w.Kind).OrderBy(k => k))) return false;
        }
        return true;
    }

    /// <summary>The most recent regeneration result, for "Regenerate now".</summary>
    public RegenerationOutcome? LastRegeneration { get; private set; }

    private void ReportRegeneration(RegenerationOutcome? outcome, string? failure, string? prefix, IReadOnlyList<string> notices, StatusKind prefixKind)
    {
        if (outcome is null)
        {
            SetStatus(StatusKind.Error, Join(prefix, notices, $"Regeneration failed: {failure}"));
            return;
        }
        var text = DescribeRegeneration(outcome);
        if (!outcome.Result.Success)
        {
            var details = string.Join(Environment.NewLine, outcome.Result.Errors.Select(e => $"{e.Path}: {e.Message}"));
            SetStatus(StatusKind.Error, Join(prefix, notices, text), details);
            return;
        }
        var kind = notices.Count > 0 ? StatusKind.Warning : prefix is null ? StatusKind.Info : prefixKind;
        SetStatus(kind, Join(prefix, notices, text));
    }

    public static string DescribeRegeneration(RegenerationOutcome outcome)
    {
        var r = outcome.Result;
        if (!r.Success)
            return r.Errors.Count == 1 ? "Regenerated with 1 error." : $"Regenerated with {r.Errors.Count} errors.";
        if (r.Written == 0 && r.Deleted == 0 && r.Renamed == 0)
            return "Start Menu is up to date.";
        var parts = new List<string>();
        if (r.Written > 0) parts.Add($"{r.Written} written");
        if (r.Renamed > 0) parts.Add($"{r.Renamed} renamed");
        if (r.Deleted > 0) parts.Add($"{r.Deleted} removed");
        return $"Start Menu updated ({string.Join(", ", parts)}).";
    }

    /// <summary>Waits for the regeneration in flight (tests and Test-run use it).</summary>
    public Task WhenRegenerated() => _regenerationTask;

    /// <summary>Settings → "Regenerate now" (§7.1 item 4). Returns a one-line result.</summary>
    public async Task<string> RegenerateNowAsync()
    {
        if (_library is null || State != MainViewState.Ready)
            return "The library is not available; nothing was regenerated.";
        StartRegeneration(null, Array.Empty<string>());
        await _regenerationTask;
        var o = LastRegeneration;
        return o is null ? StatusText ?? "Regeneration failed." : DescribeRegeneration(o);
    }

    // ------------------------------------------------------------------ status

    private void SetStatus(StatusKind kind, string text, string? details = null)
    {
        StatusKind = kind;
        StatusText = text;
        StatusDetails = details;
    }

    private static string Join(string? prefix, IReadOnlyList<string> notices, string? suffix = null)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(prefix)) parts.Add(prefix);
        parts.AddRange(notices);
        if (!string.IsNullOrEmpty(suffix)) parts.Add(suffix);
        return string.Join(" ", parts);
    }

    /// <summary>Shows a short informational message in the status area (hints from the view).</summary>
    public void ShowInfo(string text) => SetStatus(StatusKind.Info, text);

    [RelayCommand]
    private void ShowStatusDetails()
    {
        if (!HasStatusDetails) return;
        _ui.ShowMessage("Details", StatusText ?? "", StatusKind == StatusKind.Error ? MessageKind.Error : MessageKind.Info, StatusDetails);
    }

    [RelayCommand]
    private void DismissStatus() => SetStatus(StatusKind.None, "", null);

    [RelayCommand]
    private void DismissExternalError() => ExternalError = null;

    // ------------------------------------------------------------------ update check (§10.6)

    /// <summary>A newer release found by the startup check; null = none, not checked, or dismissed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateText))]
    private AvailableUpdate? _availableUpdate;

    public bool HasUpdate => AvailableUpdate is not null;
    public string UpdateText => AvailableUpdate is { } u
        ? $"STARTLAUNCHER {u.Version} is available. You have {Infrastructure.AppEnvironment.Version}."
        : "";

    /// <summary>
    /// Runs the startup check unless it is turned off in the settings. Never throws and never blocks:
    /// offline or any error simply shows nothing.
    /// </summary>
    public async Task CheckForUpdatesAsync(UpdateChecker checker, string currentVersion)
    {
        try
        {
            if (!_settings.Load().CheckForUpdates) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            AvailableUpdate = await checker.CheckAsync(currentVersion, timeout.Token);
        }
        catch (Exception)
        {
            // The check is a convenience; it must never disturb the app.
        }
    }

    [RelayCommand]
    private void OpenUpdate()
    {
        if (AvailableUpdate is { } u) _ui.OpenWithShell(u.Url);
    }

    [RelayCommand]
    private void DismissUpdate() => AvailableUpdate = null;

    // ------------------------------------------------------------------ saving

    /// <summary>
    /// Saves one edit (§8.2) and regenerates on success (§7.1 item 2). Merge notices are shown in the status.
    /// </summary>
    internal async Task<LibrarySaveResult> SaveAsync(LibraryEdit edit, string successText)
    {
        var result = await Task.Run(() => _store.Save(edit));
        if (result.Success)
        {
            ExternalError = null;
            SetLibrary(result.Library!);
            StartRegeneration(successText, result.Notices);
        }
        else
        {
            if (result.Status == SaveStatus.ReadOnly) IsReadOnly = true;
            SetStatus(StatusKind.Error, "Not saved: " + string.Join(" ", result.Errors),
                result.Errors.Count > 1 ? string.Join(Environment.NewLine, result.Errors) : null);
        }
        return result;
    }

    private EditorViewModel CreateEditor(Shortcut shortcut, bool isNew)
        => new(shortcut, isNew, () => _library?.Shortcuts ?? (IEnumerable<Shortcut>)Array.Empty<Shortcut>(), StartEntryNames, _ui,
            (s, create) => SaveAsync(create ? new LibraryEdit.Create(s) : new LibraryEdit.Update(s),
                create ? $"Created '{s.Name}'." : $"Saved '{s.Name}'."),
            () => _library,
            isNew ? null : _library?.GroupOf(shortcut.Id)?.Name);

    private bool CanEditSelected() => CanEdit && HasSingleSelection && SelectedItem is { IsSupported: true };

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void New()
    {
        var editor = CreateEditor(ShortcutFactory.Create(ShortcutType.Url), isNew: true);
        if (_ui.ShowEditor(editor) && editor.SavedId is { } id) SelectAndFocus(id);
    }

    /// <summary>"New from template…": a script shortcut pre-filled from a built-in template, opened in the editor.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void NewFromTemplate()
    {
        var template = _ui.PickScriptTemplate();
        if (template is null) return;
        var shortcut = ShortcutFactory.CreateScript(template.Shell);
        template.ApplyTo(shortcut);
        shortcut.Name = FreeName(template.SuggestedName);
        var editor = CreateEditor(shortcut, isNew: true);
        if (_ui.ShowEditor(editor) && editor.SavedId is { } id) SelectAndFocus(id);
    }

    /// <summary><paramref name="name"/>, or "name (2)", "name (3)", … whichever is not taken yet.</summary>
    private string FreeName(string name)
    {
        var taken = _library?.Shortcuts.Select(s => s.Name).ToList() ?? new List<string>();
        var candidate = name;
        for (var n = 2; taken.Any(t => ShortcutValidator.NamesEqual(t, candidate)); n++) candidate = $"{name} ({n})";
        return candidate;
    }

    private bool CanEditRow() => CanEditSelected() || (CanEdit && SelectedGroup is not null && _selection.Count == 0);

    /// <summary>Edit: opens the editor for a shortcut; on a group header it renames the group.</summary>
    [RelayCommand(CanExecute = nameof(CanEditRow))]
    private void Edit()
    {
        if (SelectedGroup is { } group)
        {
            RenameGroupCommand.Execute(group);
            return;
        }
        if (SelectedItem is not { IsSupported: true } item) return;
        var current = _library?.Shortcuts.FirstOrDefault(s => s.Id == item.Id) ?? item.Shortcut;
        var editor = CreateEditor(current.Clone(), isNew: false);
        if (_ui.ShowEditor(editor) && editor.SavedId is { } id) SelectAndFocus(id);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelected))]
    private async Task DuplicateAsync()
    {
        if (SelectedItem is not { IsSupported: true } item || _library is null) return;
        var copy = ShortcutFactory.Duplicate(item.Shortcut, _library.Shortcuts);
        // The copy goes right after the original, in the same group (§10.1).
        var result = await SaveAsync(new LibraryEdit.Create(copy, After: item.Id), $"Created '{copy.Name}'.");
        if (result.Success) SelectAndFocus(copy.Id);
    }

    private bool CanDelete() => CanEdit && (SelectedRow is not null || _selection.Count > 0);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (SelectedGroup is { } group && _selection.Count == 0)
        {
            await DeleteGroupAsync(group);
            return;
        }
        var targets = Targets().Where(t => t.Id != Guid.Empty).ToList();
        if (targets.Count == 0) return;
        var question = targets.Count == 1
            ? $"Delete '{targets[0].Name}'? Its Start Menu entry is removed."
            : $"Delete {targets.Count} shortcuts? Their Start Menu entries are removed.";
        if (!_ui.Confirm("Delete", question, "_Delete")) return;

        // One edit for the whole selection: one backup, one write, one regeneration.
        LibraryEdit edit = targets.Count == 1
            ? new LibraryEdit.Delete(targets[0].Id)
            : new LibraryEdit.Batch(targets.Select(t => (LibraryEdit)new LibraryEdit.Delete(t.Id)).ToList());
        await SaveAsync(edit, targets.Count == 1 ? $"Deleted '{targets[0].Name}'." : $"Deleted {targets.Count} shortcuts.");
    }

    private bool CanToggle(ShortcutItemViewModel? item)
        => CanEdit && (item is not null ? item.CanToggle : ToggleTargets().Count > 0);

    /// <summary>
    /// Enable/Disable (§10.1). With a row parameter (the row's own toggle) only that row changes.
    /// Without one (toolbar button, Space) it applies to the whole selection: if every selected shortcut
    /// is enabled they are all disabled, otherwise they are all enabled. Saved as one edit.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanToggle))]
    private async Task ToggleEnabledAsync(ShortcutItemViewModel? item)
    {
        var targets = item is not null
            ? (item.CanToggle ? new List<ShortcutItemViewModel> { item } : new())
            : ToggleTargets();
        if (targets.Count == 0) return;

        var current = targets
            .Select(t => _library?.Shortcuts.FirstOrDefault(s => s.Id == t.Id) ?? t.Shortcut)
            .ToList();
        var enable = !current.All(s => s.Enabled);
        var changed = current.Where(s => s.Enabled != enable).ToList();

        LibraryEdit edit = changed.Count == 1
            ? LibraryEdit.SetEnabled(changed[0], enable)
            : new LibraryEdit.Batch(changed.Select(s => (LibraryEdit)LibraryEdit.SetEnabled(s, enable)).ToList());
        var verb = enable ? "Enabled" : "Disabled";
        var result = await SaveAsync(edit,
            changed.Count == 1 ? $"{verb} '{changed[0].Name}'." : $"{verb} {changed.Count} shortcuts.");
        if (!result.Success) RebuildItems(); // reset the rows' toggles
    }

    // ------------------------------------------------------------------ groups and order (§6.7)

    /// <summary>A "Move to group" menu entry: a group, or null for "(none)". Carries its command for the menu.</summary>
    public sealed record MoveTarget(Guid? GroupId, string Label, System.Windows.Input.ICommand Command);

    /// <summary>The entries of the "Move to group" menu: every group plus "(none)".</summary>
    public IReadOnlyList<MoveTarget> MoveTargets
        => (_library?.Groups ?? Enumerable.Empty<GroupNode>())
            .Select(g => new MoveTarget(g.Id, g.Name, MoveToGroupCommand))
            .Append(new MoveTarget(null, "(none)", MoveToGroupCommand))
            .ToList();

    /// <summary>
    /// Saves a new layout unless it would create a name clash; then the change is refused with the reason.
    /// Returns true when saved.
    /// </summary>
    private async Task<bool> SaveLayoutAsync(List<LayoutNode> layout, string successText, Guid? focusKey = null)
    {
        if (_library is null) return false;
        if (ShortcutLibrary.LayoutEquals(layout, _library.Layout)) return false;
        if (LayoutOperations.FindNewProblem(_library, layout) is { } problem)
        {
            SetStatus(StatusKind.Error, "Not changed: " + problem);
            return false;
        }
        var result = await SaveAsync(new LibraryEdit.SetLayout(layout), successText);
        if (result.Success && focusKey is { } key) SelectAndFocus(key);
        return result.Success;
    }

    private string? ValidateNewGroupName(string name, Guid groupId)
    {
        if (_library is null) return null;
        if (ShortcutValidator.ValidateGroupName(name, groupId, _library) is { } error) return error;
        var layout = _library.Groups.Any(g => g.Id == groupId)
            ? LayoutOperations.RenameGroup(_library.Layout, groupId, name)
            : LayoutOperations.AddGroup(_library.Layout, groupId, name);
        return LayoutOperations.FindNewProblem(_library, layout);
    }

    private const string GroupNameHelp =
        "The group name is added to the Start Menu name of every shortcut in the group: \"taskboard\" in group \"oebb\" appears as \"taskboard oebb\".";

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task NewGroupAsync()
    {
        if (_library is null) return;
        var id = Guid.NewGuid();
        var name = _ui.AskText("New group", GroupNameHelp, "Group _name", "", n => ValidateNewGroupName(n, id), "_Create");
        if (name is null) return;
        await SaveLayoutAsync(LayoutOperations.AddGroup(_library.Layout, id, name),
            $"Created group '{ShortcutValidator.NormalizeName(name)}'. Drag shortcuts onto it to add them.", id);
    }

    private bool CanEditGroup(GroupRowViewModel? group) => CanEdit && (group ?? SelectedGroup) is not null;

    [RelayCommand(CanExecute = nameof(CanEditGroup))]
    private async Task RenameGroupAsync(GroupRowViewModel? group)
    {
        group ??= SelectedGroup;
        if (group is null || _library is null) return;
        var name = _ui.AskText("Rename group", GroupNameHelp, "Group _name", group.Name, n => ValidateNewGroupName(n, group.Id), "_Rename");
        if (name is null || name.Trim() == group.Name) return;
        await SaveLayoutAsync(LayoutOperations.RenameGroup(_library.Layout, group.Id, name),
            $"Renamed group '{group.Name}' to '{ShortcutValidator.NormalizeName(name)}'.", group.Id);
    }

    /// <summary>Deletes a group without asking; its shortcuts stay where the group was, ungrouped (§10.1).</summary>
    [RelayCommand(CanExecute = nameof(CanEditGroup))]
    private async Task DeleteGroupAsync(GroupRowViewModel? group)
    {
        group ??= SelectedGroup;
        if (group is null || _library is null) return;
        var members = _library.Groups.FirstOrDefault(g => g.Id == group.Id)?.ShortcutIds.FirstOrDefault();
        await SaveLayoutAsync(LayoutOperations.DeleteGroup(_library.Layout, group.Id),
            group.Count == 0 ? $"Deleted group '{group.Name}'."
                : $"Deleted group '{group.Name}'. Its {(group.Count == 1 ? "shortcut is" : $"{group.Count} shortcuts are")} now ungrouped.",
            members is { } first && first != Guid.Empty ? first : null);
    }

    /// <summary>Collapses or expands a group. Stored per machine in settings.json (§6.7).</summary>
    [RelayCommand]
    private void ToggleGroup(GroupRowViewModel? group)
    {
        group ??= SelectedGroup;
        if (group is null) return;
        SetGroupCollapsed(group.Id, !_collapsed.Contains(group.Id));
    }

    /// <summary>Collapses (true) or expands (false) a group; no-op if already in that state.</summary>
    public void SetGroupCollapsed(Guid groupId, bool collapsed)
    {
        if (collapsed ? !_collapsed.Add(groupId) : !_collapsed.Remove(groupId)) return;
        try
        {
            _settings.Save(_settings.Load() with { CollapsedGroups = _collapsed.ToList() });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A view preference: not worth bothering the user about.
        }
        var key = SelectedRow?.Key;
        RebuildItems();
        if (key is { } k && Find(k) is null) SelectAndFocus(groupId); // the selected shortcut was hidden
    }

    public bool IsGroupCollapsed(Guid groupId) => _collapsed.Contains(groupId);

    private bool CanMove() => CanReorder && SelectedRow is not null && (SelectedItem is null || SelectedItem.Id != Guid.Empty) && _selection.Count <= 1;

    /// <summary>Alt+↑: moves the selected row up (into or out of groups at their edges).</summary>
    [RelayCommand(CanExecute = nameof(CanMove))]
    private Task MoveUpAsync() => StepAsync(down: false);

    /// <summary>Alt+↓: moves the selected row down.</summary>
    [RelayCommand(CanExecute = nameof(CanMove))]
    private Task MoveDownAsync() => StepAsync(down: true);

    private async Task StepAsync(bool down)
    {
        if (_library is null || SelectedRow is not { } row) return;
        var layout = row switch
        {
            GroupRowViewModel g => LayoutOperations.StepGroup(_library.Layout, g.Id, down),
            ShortcutItemViewModel i => LayoutOperations.StepShortcut(_library.Layout, i.Id, down, _collapsed),
            _ => null,
        };
        if (layout is null) return;
        await SaveLayoutAsync(layout, row is GroupRowViewModel gr ? $"Moved group '{gr.Name}'." : $"Moved '{((ShortcutItemViewModel)row).Name}'.", row.Key);
    }

    private bool CanMoveToGroup(MoveTarget? target) => CanEdit && Targets().Any(t => t.Id != Guid.Empty);

    /// <summary>"Move to group ▸": moves the selected shortcuts into a group, or out of their group with "(none)".</summary>
    [RelayCommand(CanExecute = nameof(CanMoveToGroup))]
    private async Task MoveToGroupAsync(MoveTarget? target)
    {
        if (_library is null || target is null) return;
        var items = Targets().Where(t => t.Id != Guid.Empty).ToList();
        if (items.Count == 0) return;
        var layout = _library.Layout;
        foreach (var item in items) layout = LayoutOperations.MoveToGroup(layout, item.Id, target.GroupId);
        var what = items.Count == 1 ? $"'{items[0].Name}'" : $"{items.Count} shortcuts";
        await SaveLayoutAsync(layout,
            target.GroupId is null ? $"Moved {what} out of its group." : $"Moved {what} to group '{target.Label}'.",
            items[0].Id);
    }

    /// <summary>"Sort A–Z" for the whole list (groups and shortcuts by name, and inside every group).</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SortAllAsync()
    {
        if (_library is null) return;
        if (!_ui.Confirm("Sort A–Z",
                "Sort the whole list by name? Groups and ungrouped shortcuts are sorted together, and the shortcuts inside every group are sorted too. Your current order is lost.",
                "_Sort")) return;
        await SaveLayoutAsync(LayoutOperations.SortAll(_library.Layout, NameOf), "Sorted A–Z.", SelectedRow?.Key);
    }

    /// <summary>"Sort A–Z" for one group's shortcuts.</summary>
    [RelayCommand(CanExecute = nameof(CanEditGroup))]
    private async Task SortGroupAsync(GroupRowViewModel? group)
    {
        group ??= SelectedGroup;
        if (group is null || _library is null) return;
        if (!_ui.Confirm("Sort A–Z", $"Sort the shortcuts in '{group.Name}' by name? Their current order is lost.", "_Sort")) return;
        await SaveLayoutAsync(LayoutOperations.SortGroup(_library.Layout, group.Id, NameOf), $"Sorted '{group.Name}' A–Z.", group.Id);
    }

    private string NameOf(Guid id) => _library?.Shortcuts.FirstOrDefault(s => s.Id == id)?.Name ?? "";

    /// <summary>
    /// Drag and drop (§10.1): moves <paramref name="dragged"/> to <paramref name="target"/>. Refused (with the reason
    /// in the status area) while searching or when the move would create a Start Menu name clash.
    /// </summary>
    public async Task<bool> MoveAsync(ListRowViewModel dragged, LayoutTarget target)
    {
        if (_library is null || !CanReorder) return false;
        List<LayoutNode> layout;
        string text;
        switch (dragged)
        {
            case GroupRowViewModel g:
                layout = LayoutOperations.MoveGroup(_library.Layout, g.Id, target);
                text = $"Moved group '{g.Name}'.";
                break;
            case ShortcutItemViewModel i when i.Id != Guid.Empty:
                layout = LayoutOperations.MoveShortcut(_library.Layout, i.Id, target);
                var newGroup = layout.OfType<GroupNode>().FirstOrDefault(x => x.ShortcutIds.Contains(i.Id));
                text = newGroup?.Id == i.GroupId ? $"Moved '{i.Name}'."
                    : newGroup is null ? $"Moved '{i.Name}' out of '{i.GroupName}'. Start Menu name: {i.Name}"
                    : $"Moved '{i.Name}' to group '{newGroup.Name}'. Start Menu name: {ShortcutLibrary.StartMenuName(i.Name, newGroup.Name)}";
                break;
            default:
                return false;
        }
        return await SaveLayoutAsync(layout, text, dragged.Key);
    }

    // ------------------------------------------------------------------ test

    private bool CanTest() => State == MainViewState.Ready && HasSingleSelection && SelectedItem is { IsSupported: true };

    /// <summary>Test (§10.3) always runs the saved version; the editor is modal, so there are no unsaved changes here.</summary>
    [RelayCommand(CanExecute = nameof(CanTest), AllowConcurrentExecutions = true)]
    private async Task TestAsync()
    {
        if (SelectedItem is not { IsSupported: true } item || _library is null) return;
        if (!item.IsEnabled)
        {
            SetStatus(StatusKind.Warning, $"'{item.Name}' is disabled. Enable it to test it.");
            return;
        }
        await _regenerationTask; // scripts must be on disk
        var library = _library.DeepClone();
        SetStatus(StatusKind.Info, $"Testing '{item.Name}'…");
        TestRunResult result;
        try
        {
            var plan = await Task.Run(() => _regeneration.BuildPlan(library));
            result = await TestRunner.RunAsync(item.Shortcut, plan);
        }
        catch (Exception ex)
        {
            result = TestRunResult.StartFailed(ex.Message);
        }
        var kind = result.Outcome switch
        {
            TestRunOutcome.Finished or TestRunOutcome.Started => StatusKind.Success,
            _ => StatusKind.Error,
        };
        SetStatus(kind, $"Test '{item.Name}': {result.Message}");
    }

    // ------------------------------------------------------------------ import / export

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task ImportAsync()
    {
        if (_library is null) return;
        var file = _ui.PickOpenFile("Import shortcuts", LibraryFileFilter);
        if (file is null) return;
        ImportSession session;
        try
        {
            var snapshot = _library.DeepClone();
            session = await Task.Run(() => ImportSession.FromFile(file, snapshot));
        }
        catch (Exception ex) when (ex is LibraryFormatException or IOException or UnauthorizedAccessException)
        {
            SetStatus(StatusKind.Error, $"Import failed: {ex.Message}");
            _ui.ShowMessage("Import", $"The file could not be imported: {ex.Message}", MessageKind.Error);
            return;
        }
        await RunImportAsync(session, "Import");
    }

    /// <summary>The import flow (§9.2), also used by "Merge this device's shortcuts into it" (§8.1).</summary>
    internal async Task RunImportAsync(ImportSession session, string title)
    {
        var outcome = session.Resolve(conflict => _ui.AskImportConflict(conflict));
        var invalidDetails = outcome.Invalid.Count == 0 ? null
            : "Skipped invalid entries:" + Environment.NewLine
              + string.Join(Environment.NewLine, outcome.Invalid.Select(i => $"• {i.Name}: {i.Reason}"));

        if (outcome.Edit.IsEmpty)
        {
            var nothing = $"{title}: nothing to import ({outcome.Skipped} skipped, {outcome.Invalid.Count} invalid).";
            SetStatus(outcome.Invalid.Count > 0 ? StatusKind.Warning : StatusKind.Info, nothing, invalidDetails);
            _ui.ShowMessage(title, nothing, outcome.Invalid.Count > 0 ? MessageKind.Warning : MessageKind.Info, invalidDetails);
            return;
        }

        var summary = $"{title}: {outcome.Added} added, {outcome.Renamed} renamed, {outcome.Replaced} replaced, "
                      + $"{outcome.Skipped} skipped, {outcome.Invalid.Count} invalid.";
        var result = await SaveAsync(outcome.Edit, summary);
        if (result.Success)
        {
            if (invalidDetails is not null) StatusDetails = invalidDetails;
            _ui.ShowMessage(title, summary, outcome.Invalid.Count > 0 ? MessageKind.Warning : MessageKind.Info, invalidDetails);
        }
        else
        {
            _ui.ShowMessage(title, "Nothing was imported.", MessageKind.Error, string.Join(Environment.NewLine, result.Errors));
        }
    }

    private bool CanExport() => State == MainViewState.Ready && _library is not null;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        if (_library is null) return;
        IReadOnlyList<Guid>? ids = null;
        IReadOnlyList<Guid>? groupIds = null;
        if (SelectedGroup is { } group && _selection.Count == 0)
        {
            var members = _library.Groups.FirstOrDefault(g => g.Id == group.Id)?.ShortcutIds.ToList() ?? new List<Guid>();
            var choice = _ui.Choose("Export", "What do you want to export?",
                new[] { $"_All shortcuts ({_all.Count})", $"The group '{group.Name}' ({members.Count})" }, 1);
            if (choice is null) return;
            if (choice == 1)
            {
                ids = members;
                groupIds = new[] { group.Id };
            }
        }
        else
        {
            var selected = (_selection.Count > 0 ? _selection : SelectedItem is { } s ? new[] { s } : Array.Empty<ShortcutItemViewModel>())
                .Where(i => i.IsSupported).ToList();
            if (selected.Count > 0 && selected.Count < _all.Count)
            {
                var choice = _ui.Choose("Export", "Which shortcuts do you want to export?",
                    new[] { $"_All shortcuts ({_all.Count})", $"_Selected shortcuts ({selected.Count})" });
                if (choice is null) return;
                if (choice == 1) ids = selected.Select(i => i.Id).ToList();
            }
        }
        var file = _ui.PickSaveFile("Export shortcuts", LibraryFileFilter, AppPaths.LibraryFileName);
        if (file is null) return;
        var library = _library.DeepClone();
        try
        {
            await Task.Run(() => Exporter.ExportToFile(library, file, ids, groupIds));
            var count = ids?.Count ?? library.Shortcuts.Count;
            SetStatus(StatusKind.Success, $"Exported {count} shortcut{(count == 1 ? "" : "s")} to {file}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(StatusKind.Error, $"Export failed: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ settings & location

    [RelayCommand]
    private void OpenSettings() => _ui.ShowSettings(new SettingsViewModel(this, new Core.Licensing.LicenseVerifier()));

    /// <summary>
    /// Settings → Library location → Change… (§8.1). Asks "Use the library found there" (default) /
    /// "Merge this device's shortcuts into it" when the folder already has a library.
    /// </summary>
    public async Task ChangeLocationAsync(string folder)
    {
        var choice = ExistingLibraryChoice.UseExisting;
        var target = Path.Combine(Path.GetFullPath(folder), AppPaths.LibraryFileName);
        var same = string.Equals(target, Path.GetFullPath(_store.LibraryPath), StringComparison.OrdinalIgnoreCase);
        if (same)
        {
            SetStatus(StatusKind.Info, "The library is already stored in that folder.");
            return;
        }
        if (LibraryStore.FolderHasLibrary(folder))
        {
            var options = new List<string> { "_Use the library found there" };
            if (State == MainViewState.Ready && !IsReadOnly) options.Add("_Merge this device's shortcuts into it");
            var pick = _ui.Choose("Library found",
                $"{folder} already contains a STARTLAUNCHER library.", options, 0);
            if (pick is null) return;
            choice = pick == 1 ? ExistingLibraryChoice.Merge : ExistingLibraryChoice.UseExisting;
        }
        else if (State != MainViewState.Ready)
        {
            // Nothing to move: offer an explicit new library there (§8.4).
            if (!_ui.Confirm("No library there",
                    $"{folder} contains no library. Create a new, empty library there?", "_Create library")) return;
            ApplyLoad(await Task.Run(() => _store.CreateEmptyLibraryAt(folder)));
            return;
        }

        var result = await Task.Run(() => _store.ChangeLocation(folder, choice));
        if (!result.Success)
        {
            SetStatus(StatusKind.Error, result.Error ?? "The library location could not be changed.");
            _ui.ShowMessage("Library location", result.Error ?? "The library location could not be changed.", MessageKind.Error);
            return;
        }
        ApplyLoad(result.Load);
        if (result.LibraryToMerge is not null && _library is not null && !IsReadOnly)
        {
            try
            {
                var session = ImportSession.FromLibrary(result.LibraryToMerge, _library.DeepClone());
                await RunImportAsync(session, "Merge");
            }
            catch (LibraryFormatException ex)
            {
                SetStatus(StatusKind.Error, $"Merge failed: {ex.Message}");
            }
        }
    }

    // ------------------------------------------------------------------ unreachable library (§8.4)

    [RelayCommand]
    private async Task RetryAsync()
    {
        State = MainViewState.Loading;
        ApplyLoad(await Task.Run(_store.Load));
    }

    [RelayCommand]
    private async Task ChooseAnotherLocationAsync()
    {
        var folder = _ui.PickFolder("Choose the folder that contains your library", SafeDirectory(LibraryPath));
        if (folder is null) return;
        await ChangeLocationAsync(folder);
    }

    [RelayCommand]
    private async Task RestoreFromBackupAsync()
    {
        var backups = _store.ListBackups();
        if (backups.Count == 0)
        {
            _ui.ShowMessage("Restore from backup", "There are no backups yet.", MessageKind.Info);
            return;
        }
        var backup = _ui.PickBackup(backups);
        if (backup is null) return;
        if (!_ui.Confirm("Restore from backup",
                $"Replace the library at {LibraryPath} with the backup '{backup.FileName}'?", "_Restore")) return;
        var result = await Task.Run(() => _store.RestoreFromBackup(backup.FullPath));
        if (result is LibraryLoadResult.Loaded)
        {
            ApplyLoad(result, message: $"Restored '{backup.FileName}'.");
        }
        else
        {
            var msg = result switch
            {
                LibraryLoadResult.Invalid i => i.Message,
                LibraryLoadResult.Unreadable u => u.Message,
                _ => "The backup could not be restored.",
            };
            _ui.ShowMessage("Restore from backup", msg, MessageKind.Error);
        }
    }

    [RelayCommand]
    private async Task CreateEmptyLibraryAsync()
    {
        if (!_ui.Confirm("Create a new empty library",
                $"Create a new, empty library at {LibraryPath}? An existing file there is backed up first. "
                + "Regeneration then removes all STARTLAUNCHER entries from the Start Menu.", "_Create")) return;
        ApplyLoad(await Task.Run(() => _store.CreateEmptyLibraryAt(LibraryPath)));
    }

    [RelayCommand]
    private void OpenLibraryFolder() => _ui.ShowInExplorer(LibraryPath);

    private static string? SafeDirectory(string file)
    {
        try
        {
            var dir = Path.GetDirectoryName(file);
            while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
            return dir;
        }
        catch (ArgumentException) { return null; }
    }

    // ------------------------------------------------------------------ file watcher (§8.3)

    private void OnWatcherChanged()
    {
        if (_sync is null) _ = OnLibraryFileChangedAsync();
        else _sync.Post(_ => _ = OnLibraryFileChangedAsync(), null);
    }

    /// <summary>
    /// External change: reload if the hash differs, refresh and regenerate. On read/parse failure keep the
    /// current state and show a non-blocking banner (no regeneration). An open editor keeps its input.
    /// </summary>
    internal async Task OnLibraryFileChangedAsync()
    {
        if (State == MainViewState.Loading) return;
        if (State == MainViewState.Unavailable)
        {
            // The library may have come back (sync client started): try again quietly.
            var again = await Task.Run(_store.Load);
            if (again is LibraryLoadResult.Loaded) ApplyLoad(again);
            return;
        }

        LibraryLoadResult? result;
        try
        {
            result = await Task.Run(_store.ReloadIfChanged);
        }
        catch (Exception ex)
        {
            ExternalError = $"The library changed on disk but could not be read ({ex.Message}). Showing the last version.";
            return;
        }
        switch (result)
        {
            case null:
                return; // unchanged, including our own saves
            case LibraryLoadResult.Loaded loaded:
                ExternalError = null;
                SetLibrary(loaded.Library);
                StartRegeneration("The library was changed on disk and has been reloaded.", Array.Empty<string>(), StatusKind.Info);
                break;
            case LibraryLoadResult.NotFound:
                ExternalError = "The library file disappeared from disk. Showing the last version; your Start Menu entries are unchanged.";
                break;
            case LibraryLoadResult.Unreadable u:
                ExternalError = $"The library changed on disk but could not be read: {u.Message}";
                break;
            case LibraryLoadResult.Invalid i:
                ExternalError = $"The library changed on disk but is invalid: {i.Message}. Showing the last version.";
                break;
        }
    }

    public void Dispose()
    {
        _watcher.Changed -= OnWatcherChanged;
        _watcher.Dispose();
    }
}
