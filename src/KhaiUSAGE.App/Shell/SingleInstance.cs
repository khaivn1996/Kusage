using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// One app instance per user session. A second instance signals the first (which opens its popup)
/// and exits. <c>--exit</c> signals a separate exit event and waits for the mutex to be released.
/// Instances started with <c>--data-dir</c> use names suffixed with a hash of that
/// directory, so a test instance can run beside the real one.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string MutexBaseName = @"Local\KhaiUSAGE.App";
    public const string ShowEventBaseName = @"Local\KhaiUSAGE.App.Show";
    public const string ExitEventBaseName = @"Local\KhaiUSAGE.App.Exit";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly EventWaitHandle _exitEvent;
    private RegisteredWaitHandle? _registration;
    private RegisteredWaitHandle? _exitRegistration;
    private bool _disposed;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent, EventWaitHandle exitEvent)
    {
        _mutex = mutex;
        _showEvent = showEvent;
        _exitEvent = exitEvent;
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
    /// The show and exit events are created before the mutex is checked, so a signal sent while the
    /// first instance is still starting stays pending until it listens.
    /// </summary>
    public static SingleInstance? TryAcquire(string suffix)
    {
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventBaseName + suffix);
        EventWaitHandle? exitEvent = null;
        Mutex mutex;
        bool owned;
        try
        {
            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventBaseName + suffix);
            mutex = new Mutex(initiallyOwned: true, MutexBaseName + suffix, out owned);
        }
        catch
        {
            exitEvent?.Dispose();
            showEvent.Dispose();
            throw;
        }

        if (owned) return new SingleInstance(mutex, showEvent, exitEvent);

        mutex.Dispose();
        exitEvent.Dispose();
        using (showEvent) showEvent.Set();
        return null;
    }

    /// <summary>
    /// Asks the instance that owns the mutex for <paramref name="suffix"/> to exit, then waits for it to release
    /// the mutex. True when no instance runs or the mutex could be acquired (and was released again) within
    /// <paramref name="timeout"/>; false when the instance is still running after it.
    /// Must not be called on a thread that owns that mutex (it is re-entrant).
    /// </summary>
    public static bool RequestExit(string suffix, TimeSpan timeout)
    {
        if (!Mutex.TryOpenExisting(MutexBaseName + suffix, out var mutex)) return true;
        using (mutex)
        {
            using (var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventBaseName + suffix))
                exitEvent.Set();

            bool acquired;
            try
            {
                acquired = mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                // The instance ended without releasing it (crash or kill): it is gone, and we now own the mutex.
                acquired = true;
            }

            if (acquired) mutex.ReleaseMutex();
            return acquired;
        }
    }

    /// <summary>Calls <paramref name="onShowRequested"/> on a ThreadPool thread each time another instance starts.</summary>
    public void ListenForShowRequests(Action onShowRequested)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registration ??= ThreadPool.RegisterWaitForSingleObject(
            _showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Calls <paramref name="onExit"/> on a ThreadPool thread each time <see cref="RequestExit"/> signals this instance.</summary>
    public void ListenForExitRequests(Action onExit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _exitRegistration ??= ThreadPool.RegisterWaitForSingleObject(
            _exitEvent, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Must run on the thread that called <see cref="TryAcquire"/> (mutex ownership is per thread).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _registration?.Unregister(null);
        _exitRegistration?.Unregister(null);
        _showEvent.Dispose();
        _exitEvent.Dispose();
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
