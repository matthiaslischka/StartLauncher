using StartLauncher.Core.Library;

namespace StartLauncher.App.Services;

/// <summary>Watches the library file while the GUI is open (§8.3).</summary>
public interface ILibraryWatcher : IDisposable
{
    /// <summary>(Re)starts watching the folder of <paramref name="libraryFile"/>. Replaces any previous watch.</summary>
    void Watch(string libraryFile);

    /// <summary>Raised on a thread-pool thread, 500 ms after the last relevant file event.</summary>
    event Action? Changed;
}

/// <summary>
/// <see cref="FileSystemWatcher"/> on the library's directory, filtered to <c>startlauncher.json</c>
/// (changes, creations, renames to that name, deletions), debounced 500 ms (§8.3). Reading with retry and
/// the hash comparison are done by <see cref="LibraryStore.ReloadIfChanged"/>.
/// </summary>
public sealed class LibraryWatcher : ILibraryWatcher
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

    private readonly object _gate = new();
    private readonly Timer _timer;
    private FileSystemWatcher? _watcher;
    private string? _watchedFile;

    public LibraryWatcher()
    {
        _timer = new Timer(_ => Changed?.Invoke(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action? Changed;

    public void Watch(string libraryFile)
    {
        lock (_gate)
        {
            var full = Path.GetFullPath(libraryFile);
            if (_watcher is not null && string.Equals(_watchedFile, full, StringComparison.OrdinalIgnoreCase)) return;
            StopCore();
            _watchedFile = full;
            var dir = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return; // unreachable: "Retry" covers it
            try
            {
                var w = new FileSystemWatcher(dir, Path.GetFileName(full))
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                };
                w.Changed += (_, _) => Kick();
                w.Created += (_, _) => Kick();
                w.Deleted += (_, _) => Kick();
                w.Renamed += (_, e) =>
                {
                    if (LibraryStore.IsLibraryFileName(Path.GetFileName(e.FullPath))) Kick();
                };
                w.Error += (_, _) => Kick();
                w.EnableRaisingEvents = true;
                _watcher = w;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or PlatformNotSupportedException)
            {
                _watcher = null;
            }
        }
    }

    private void Kick()
    {
        lock (_gate)
        {
            if (_watcher is null) return;
            _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void StopCore()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        if (_watcher is null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    public void Dispose()
    {
        lock (_gate) StopCore();
        _timer.Dispose();
    }
}
