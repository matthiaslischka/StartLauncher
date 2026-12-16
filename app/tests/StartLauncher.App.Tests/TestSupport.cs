using StartLauncher.App.Services;
using StartLauncher.App.ViewModels;
using StartLauncher.Core;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;
using StartLauncher.Windows;
using StartLauncher.Windows.Regenerator;

namespace StartLauncher.App.Tests;

/// <summary>Records dialog calls and answers them from configurable callbacks.</summary>
public sealed class FakeUi : IUiServices
{
    public List<string> Calls { get; } = new();
    public bool ConfirmAnswer { get; set; } = true;
    public Func<IReadOnlyList<string>, int?> ChooseAnswer { get; set; } = _ => 0;
    public string? OpenFile { get; set; }
    public string? SaveFile { get; set; }
    public string? Folder { get; set; }
    public Func<EditorViewModel, bool> Editor { get; set; } = _ => false;
    public Func<ImportConflict, ConflictDecision> Conflict { get; set; } = _ => new ConflictDecision(ConflictResolution.Skip);
    public List<(string Title, string Message, MessageKind Kind, string? Details)> Messages { get; } = new();
    public Theme? AppliedTheme { get; private set; }

    public bool Confirm(string title, string message, string confirmText, string cancelText = "Cancel")
    {
        Calls.Add("Confirm:" + title);
        return ConfirmAnswer;
    }

    public int? Choose(string title, string message, IReadOnlyList<string> options, int defaultIndex = 0)
    {
        Calls.Add("Choose:" + title);
        return ChooseAnswer(options);
    }

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, string? details = null)
        => Messages.Add((title, message, kind, details));

    /// <summary>The answer AskText gives (null = cancel); the last validation error is kept in <see cref="LastTextError"/>.</summary>
    public string? TextAnswer { get; set; }
    public string? LastTextError { get; private set; }
    public string? AskText(string title, string message, string label, string initial, Func<string, string?> validate, string okText)
    {
        Calls.Add("AskText:" + title);
        if (TextAnswer is null) return null;
        LastTextError = validate(TextAnswer);
        return LastTextError is null ? TextAnswer : null;
    }
    public string? PickOpenFile(string title, string filter, string? initialFile = null) => OpenFile;
    public string? PickSaveFile(string title, string filter, string defaultFileName) => SaveFile;
    public string? PickFolder(string title, string? initialFolder = null) => Folder;
    public bool ShowEditor(EditorViewModel editor) => Editor(editor);
    public ConflictDecision AskImportConflict(ImportConflict conflict) => Conflict(conflict);
    public int? PickIconIndex(string exeOrDll) => 0;
    public Core.Templates.ScriptTemplate? TemplateToPick { get; set; }
    public Core.Templates.ScriptTemplate? PickScriptTemplate() => TemplateToPick;
    public BackupInfo? PickBackup(IReadOnlyList<BackupInfo> backups) => backups.FirstOrDefault();
    public void ShowSettings(SettingsViewModel settings) => Calls.Add("Settings");
    public void ApplyTheme(Theme theme) => AppliedTheme = theme;
    public void OpenWithShell(string target) => Calls.Add("Open:" + target);
    public void ShowInExplorer(string file) => Calls.Add("Explorer:" + file);
}

public sealed class FakeWatcher : ILibraryWatcher
{
    public string? Watched { get; private set; }
    public event Action? Changed;
    public void Watch(string libraryFile) => Watched = libraryFile;
    public void Raise() => Changed?.Invoke();
    public void Dispose() { }
}

/// <summary>Temp roots + a wired <see cref="MainViewModel"/> (real store and regenerator, fake UI).</summary>
public sealed class AppFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sl-app-tests-" + Guid.NewGuid().ToString("N"));
    public AppPaths Paths { get; }
    public SettingsStore Settings { get; }
    public FakeUi Ui { get; } = new();
    public FakeWatcher Watcher { get; } = new();

    public AppFixture()
    {
        Paths = new AppPaths(Path.Combine(Root, "local"), Path.Combine(Root, "startmenu", "STARTLAUNCHER"));
        Directory.CreateDirectory(Paths.LocalDataDir);
        Settings = new SettingsStore(Paths);
    }

    public void Seed(params Shortcut[] shortcuts) => SeedLibrary(new ShortcutLibrary { Shortcuts = [.. shortcuts] });

    public void SeedLibrary(ShortcutLibrary library)
    {
        Settings.Save(new LocalSettings());
        File.WriteAllBytes(Paths.DefaultLibraryPath, LibrarySerializer.Serialize(library));
    }

    /// <summary>A library with a newer schemaVersion (the serializer refuses to write one).</summary>
    public void SeedNewerSchema(int schemaVersion, string urlShortcutName)
    {
        Settings.Save(new LocalSettings());
        var json = LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [Make.Url(urlShortcutName)] });
        var text = System.Text.Encoding.UTF8.GetString(json).Replace($"\"schemaVersion\": {ShortcutLibrary.CurrentSchemaVersion}", $"\"schemaVersion\": {schemaVersion}");
        Assert.Contains($"\"schemaVersion\": {schemaVersion}", text);
        File.WriteAllText(Paths.DefaultLibraryPath, text, new System.Text.UTF8Encoding(false));
    }

    public ShortcutLibrary ReadDisk() => LibrarySerializer.Deserialize(File.ReadAllBytes(Paths.DefaultLibraryPath));

    public MainViewModel CreateMain()
    {
        var store = new LibraryStore(Paths, Settings);
        var regen = new RegenerationService(new WindowsGenerationEnvironment(Paths));
        return new MainViewModel(Paths, Settings, store, regen, Ui, Watcher, Task.FromResult<IReadOnlyList<string>>(new[] { "Notepad" }));
    }

    public async Task<MainViewModel> StartAsync()
    {
        var vm = CreateMain();
        await vm.InitializeAsync();
        await vm.WhenRegenerated();
        return vm;
    }

    public string LinkPath(string name) => Path.Combine(Paths.StartMenuOwnedDir, name + ".lnk");

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch { /* best effort */ }
    }
}

public static class Make
{
    public static UrlShortcut Url(string name, string url = "https://example.com/")
        => new() { Id = Guid.NewGuid(), Name = name, Url = url };

    public static FolderShortcut Folder(string name, string path)
        => new() { Id = Guid.NewGuid(), Name = name, Path = path };

    public static ScriptShortcut Script(string name, string content = "exit /b 0")
    {
        var s = ShortcutFactory.CreateScript(ScriptShell.Cmd, name);
        s.Content = content;
        return s;
    }
}
