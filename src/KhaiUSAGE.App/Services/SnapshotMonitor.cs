using System.IO;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.App.Services;

/// <summary>
/// Watches usage.json and exposes the latest valid snapshot. Changes are debounced; <see cref="Changed"/>
/// is raised on a ThreadPool thread, so UI code must marshal to its dispatcher.
/// </summary>
public sealed class SnapshotMonitor(string dataDirectory, TimeSpan debounce) : IDisposable
{
    private readonly object _gate = new();
    private readonly SnapshotStore _store = new(dataDirectory);
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _timer;
    private UsageSnapshot? _current;
    private DateTimeOffset? _lastReadErrorUtc;
    private bool _watcherFailed;
    private bool _disposed;

    public UsageSnapshot? Current
    {
        get { lock (_gate) return _current; }
    }

    public DateTimeOffset? LastReadErrorUtc
    {
        get { lock (_gate) return _lastReadErrorUtc; }
    }

    public event Action? Changed;

    /// <summary>
    /// True while the watcher is alive: started, not disposed, no watcher error (e.g. the data directory was
    /// deleted) and the directory still exists.
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                if (_disposed || _watcher is null || _watcherFailed || !_watcher.EnableRaisingEvents) return false;
            }
            return Directory.Exists(dataDirectory);
        }
    }

    /// <summary>
    /// Called periodically: when the watcher is not running (Start failed, or the data directory was deleted and
    /// the watcher died), drops it and tries <see cref="Start"/> again, then <see cref="Refresh"/>es. Never throws;
    /// a failed restart is retried on the next call.
    /// </summary>
    public void Recover()
    {
        if (IsRunning) return;

        FileSystemWatcher? deadWatcher;
        System.Threading.Timer? deadTimer;
        lock (_gate)
        {
            if (_disposed) return;
            deadWatcher = _watcher;
            deadTimer = _timer;
            _watcher = null;
            _timer = null;
            _watcherFailed = false;
        }
        deadWatcher?.Dispose();
        deadTimer?.Dispose();

        try
        {
            Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine("SnapshotMonitor restart failed: " + e);
        }

        try
        {
            Refresh();
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("SnapshotMonitor refresh after restart failed: " + e);
        }
    }

    /// <summary>Creates the directory if needed, performs one synchronous read (no Changed event) and starts watching.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _watcher is not null) return;

            Directory.CreateDirectory(dataDirectory);
            var watcher = new FileSystemWatcher(dataDirectory, SnapshotStore.FileName)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            watcher.Error += OnWatcherError;
            try
            {
                watcher.EnableRaisingEvents = true;
                _timer = new System.Threading.Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
            }
            catch
            {
                watcher.Dispose();
                throw;
            }

            _watcher = watcher;

            ReadLocked();
        }
    }

    /// <summary>Synchronous re-read, callable from any thread. Raises Changed if the state changed.</summary>
    public void Refresh()
    {
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = ReadLocked();
        }

        if (changed) RaiseChanged();
    }

    /// <summary>Invokes each subscriber separately so one throwing handler cannot starve the others.</summary>
    private void RaiseChanged()
    {
        var handlers = Changed;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine("SnapshotMonitor subscriber failed: " + e);
            }
        }
    }

    /// <summary>Timer callback: must never throw, an escaping exception would crash the process.</summary>
    private void OnTimer(object? state)
    {
        try
        {
            Refresh();
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("SnapshotMonitor refresh failed: " + e);
        }
    }

    /// <summary>
    /// The watcher reports an error when its buffer overflowed or its directory went away (deleted). Either way
    /// re-read soon; a watcher that stopped raising events is marked failed so <see cref="Recover"/> replaces it.
    /// </summary>
    private void OnWatcherError(object? sender, ErrorEventArgs e)
    {
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(sender, _watcher)) return;
            if (e.GetException() is not InternalBufferOverflowException || !Directory.Exists(dataDirectory))
                _watcherFailed = true;
        }
        OnFileEvent(sender, e);
    }

    private void OnFileEvent(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                _timer?.Change(debounce, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // disposed concurrently
            }
        }
    }

    /// <summary>Re-reads the file; returns true when Current or the read-error state changed. Caller holds the lock.</summary>
    private bool ReadLocked()
    {
        var previous = _current;
        var previousHadError = _lastReadErrorUtc is not null;

        if (!File.Exists(_store.FilePath))
        {
            _current = null;
            _lastReadErrorUtc = null;
        }
        else
        {
            var snapshot = _store.TryRead();
            if (snapshot is null)
            {
                _lastReadErrorUtc = DateTimeOffset.UtcNow;
            }
            else
            {
                _current = snapshot;
                _lastReadErrorUtc = null;
            }
        }

        return !Equals(previous, _current) || previousHadError != (_lastReadErrorUtc is not null);
    }

    public void Dispose()
    {
        FileSystemWatcher? watcher;
        System.Threading.Timer? timer;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            watcher = _watcher;
            timer = _timer;
            _watcher = null;
            _timer = null;
        }

        watcher?.Dispose();
        timer?.Dispose();
    }
}
