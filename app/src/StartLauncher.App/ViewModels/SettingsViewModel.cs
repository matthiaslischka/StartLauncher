using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StartLauncher.App.Infrastructure;
using StartLauncher.App.Services;
using StartLauncher.Core.Licensing;
using StartLauncher.Core.Settings;

namespace StartLauncher.App.ViewModels;

/// <summary>
/// The settings page (§10.4): library location, theme, Regenerate now, license (§12), about.
/// Nothing else (§3).
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly LicenseVerifier _licenses;
    private readonly IUiServices _ui;
    private bool _loading;

    public SettingsViewModel(MainViewModel main, LicenseVerifier licenses)
    {
        _main = main;
        _licenses = licenses;
        _ui = main.Ui;
        _main.PropertyChanged += OnMainPropertyChanged;
        _loading = true;
        var loaded = main.Settings.Load();
        SelectedTheme = loaded.Theme;
        CheckForUpdates = loaded.CheckForUpdates;
        _loading = false;
        LicenseText = _licenses.GetInstalledStatus(main.Paths).DisplayText;
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.LibraryPath)) OnPropertyChanged(nameof(LibraryPath));
    }

    /// <summary>Call when the view closes.</summary>
    public void Detach() => _main.PropertyChanged -= OnMainPropertyChanged;

    public string LibraryPath => _main.LibraryPath;
    public string Version => AppEnvironment.Version;
    public string LocalDataFolder => _main.Paths.LocalDataDir;

    public IReadOnlyList<Option<Theme>> ThemeOptions { get; } = new[]
    {
        new Option<Theme>(Theme.System, "System"),
        new Option<Theme>(Theme.Light, "Light"),
        new Option<Theme>(Theme.Dark, "Dark"),
    };

    [ObservableProperty] private Theme _selectedTheme;
    [ObservableProperty] private bool _checkForUpdates;
    [ObservableProperty] private string _licenseText = "";
    [ObservableProperty] private string? _licenseError;
    [ObservableProperty] private string? _regenerateResult;
    [ObservableProperty] private string? _locationMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegenerateNowCommand), nameof(ChangeLocationCommand))]
    private bool _isBusy;

    partial void OnSelectedThemeChanged(Theme value)
    {
        if (_loading) return;
        _ui.ApplyTheme(value);
        try
        {
            var settings = _main.Settings;
            settings.Save(settings.Load() with { Theme = value });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.ShowMessage("Theme", $"The theme could not be saved: {ex.Message}", MessageKind.Warning);
        }
    }

    partial void OnCheckForUpdatesChanged(bool value)
    {
        if (_loading) return;
        try
        {
            var settings = _main.Settings;
            settings.Save(settings.Load() with { CheckForUpdates = value });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.ShowMessage("Updates", $"The setting could not be saved: {ex.Message}", MessageKind.Warning);
        }
    }

    private bool NotBusy() => !IsBusy;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ChangeLocationAsync()
    {
        var folder = _ui.PickFolder("Choose the folder for your library (for example a Dropbox or OneDrive folder)",
            Path.GetDirectoryName(LibraryPath));
        if (folder is null) return;
        IsBusy = true;
        LocationMessage = null;
        try
        {
            await _main.ChangeLocationAsync(folder);
            LocationMessage = _main.StatusText;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenFolder() => _ui.ShowInExplorer(LibraryPath);

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RegenerateNowAsync()
    {
        IsBusy = true;
        RegenerateResult = "Regenerating…";
        try
        {
            RegenerateResult = await _main.RegenerateNowAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void LoadLicense()
    {
        var file = _ui.PickOpenFile("Load license file", "License files (*.json;*.lic)|*.json;*.lic|All files (*.*)|*.*");
        if (file is null) return;
        var result = _licenses.LoadAndInstall(file, _main.Paths);
        if (result.Success)
        {
            LicenseError = null;
            LicenseText = result.Status.DisplayText;
        }
        else
        {
            // An invalid file changes nothing (§12).
            LicenseError = result.Error ?? LicenseStatus.InvalidText;
        }
    }

    [RelayCommand]
    private void Buy() => _ui.OpenWithShell(AppLinks.BuyCommercialLicense);

    [RelayCommand]
    private void OpenWebsite() => _ui.OpenWithShell(AppLinks.Website);

    [RelayCommand]
    private void OpenDocumentation() => _ui.OpenWithShell(AppLinks.Documentation);

    [RelayCommand]
    private void OpenReleaseNotes() => _ui.OpenWithShell(AppLinks.ReleaseNotes);
}
