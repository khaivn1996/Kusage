using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// One app instance per user session. A second instance signals the first (which opens its popup)
/// and exits. Instances started with <c>--data-dir</c> use names suffixed with a hash of that
/// directory, so a test instance can run beside the real one.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string MutexBaseName = @"Local\KhaiUSAGE.App";
    public const string ShowEventBaseName = @"Local\KhaiUSAGE.App.Show";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent)
    {
        _mutex = mutex;
        _showEvent = showEvent;
    }

    /// <summary>"" for the default data directory, otherwise "." + 16 hex chars of SHA-256 of the full path.</summary>
    public static string SuffixFor(string? overriddenDataDirectory)
    {
        if (overriddenDataDirectory is null) return "";
        var full = Path.GetFullPath(overriddenDataDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        return "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)), 0, 8);
    }

    /// <summary>
    /// Returns the owning instance, or null after signalling the instance that already runs.
    /// The show event is created before the mutex is checked, so a signal sent while the first
    /// instance is still starting stays pending until it listens.
    /// </summary>
    public static SingleInstance? TryAcquire(string suffix)
    {
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventBaseName + suffix);
        Mutex mutex;
        bool owned;
        try
        {
            mutex = new Mutex(initiallyOwned: true, MutexBaseName + suffix, out owned);
        }
        catch
        {
            showEvent.Dispose();
            throw;
        }

        if (owned) return new SingleInstance(mutex, showEvent);

        mutex.Dispose();
        using (showEvent) showEvent.Set();
        return null;
    }

    /// <summary>Calls <paramref name="onShowRequested"/> on a ThreadPool thread each time another instance starts.</summary>
    public void ListenForShowRequests(Action onShowRequested)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registration ??= ThreadPool.RegisterWaitForSingleObject(
            _showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Must run on the thread that called <see cref="TryAcquire"/> (mutex ownership is per thread).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _registration?.Unregister(null);
        _showEvent.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // not owned by this thread; closing the handle below still frees it at process exit
        }
        _mutex.Dispose();
    }
}
