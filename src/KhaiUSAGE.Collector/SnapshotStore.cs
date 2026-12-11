using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KhaiUSAGE.Collector;

/// <summary>
/// Reads and atomically writes usage.json. Writes go through <see cref="AtomicFile"/>: a temp file in the
/// same directory, flushed to disk, then replaced over the target (File.Replace), so a crash or power loss
/// never leaves a half-written usage.json. A per-directory named mutex serialises concurrent Collectors.
/// </summary>
public sealed class SnapshotStore(string directory)
{
    public const string FileName = "usage.json";

    /// <summary>Waits between attempts (about 0.75 s in total) to read a usage.json that exists but is briefly unreadable.</summary>
    private static readonly int[] ReadRetryDelaysMs = [50, 100, 200, 400];

    private readonly Action<int> _waitBeforeReadRetry = Thread.Sleep;

    /// <summary>Test seam: replaces the sleep between read retries in <see cref="Update"/>.</summary>
    internal SnapshotStore(string directory, Action<int> waitBeforeReadRetry) : this(directory) =>
        _waitBeforeReadRetry = waitBeforeReadRetry;

    public string FilePath => Path.Combine(directory, FileName);

    /// <summary>Opens usage.json so it never blocks the Collector's atomic replace or a delete.</summary>
    internal FileStream OpenForRead() =>
        new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public UsageSnapshot? TryRead()
    {
        try
        {
            using var stream = OpenForRead();
            var snapshot = JsonSerializer.Deserialize(stream, SnapshotJsonContext.Default.UsageSnapshot);
            return IsValid(snapshot) ? snapshot : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Write(UsageSnapshot snapshot) =>
        AtomicFile.Write(FilePath, stream =>
            JsonSerializer.Serialize(stream, snapshot, SnapshotJsonContext.Default.UsageSnapshot));

    /// <summary>
    /// Read-merge-write under a cross-process lock. Returns the snapshot now on disk (or null).
    /// Throws, writing nothing, when usage.json exists but stays unreadable (see <see cref="ReadExistingForUpdate"/>).
    /// </summary>
    public UsageSnapshot? Update(Func<UsageSnapshot?, UsageSnapshot?> merge, TimeSpan lockTimeout) =>
        WithLock(lockTimeout, () =>
        {
            var existing = ReadExistingForUpdate();
            var merged = merge(existing);
            if (merged is null) return existing;
            Write(merged);
            return merged;
        });

    /// <summary>Deletes usage.json under the same lock as Update. True if the file is gone afterwards.</summary>
    public bool Delete(TimeSpan lockTimeout) =>
        WithLock(lockTimeout, () =>
        {
            try
            {
                File.Delete(FilePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // fall through to the existence check
            }
            return !File.Exists(FilePath);
        });

    /// <summary>
    /// Reads usage.json for a read-merge-write. Only a missing file (or directory) means "no snapshot yet".
    /// A file that opens but does not parse or validate also yields null, as <see cref="TryRead"/> does: it holds
    /// no usable value to protect, and rewriting it is how it heals. Any other I/O or permission error (a sharing
    /// violation from an AV scanner or backup tool, access denied, ...) is retried briefly and then thrown, so a
    /// merge never starts from "nothing" while a real, possibly higher, snapshot is on disk but unreadable.
    /// </summary>
    private UsageSnapshot? ReadExistingForUpdate()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = OpenForRead();
                var snapshot = JsonSerializer.Deserialize(stream, SnapshotJsonContext.Default.UsageSnapshot);
                return IsValid(snapshot) ? snapshot : null;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < ReadRetryDelaysMs.Length)
            {
                _waitBeforeReadRetry(ReadRetryDelaysMs[attempt]);
            }
        }
    }

    private T WithLock<T>(TimeSpan lockTimeout, Func<T> action)
    {
        using var mutex = new Mutex(initiallyOwned: false, MutexName());
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(lockTimeout);
        }
        catch (AbandonedMutexException)
        {
            acquired = true; // previous holder died; the file itself is still whole thanks to atomic writes
        }

        if (!acquired) throw new TimeoutException("Snapshot lock not acquired.");

        try
        {
            return action();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private string MutexName()
    {
        var full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)), 0, 8);
        return @"Local\KhaiUSAGE.Snapshot." + hash;
    }

    private static bool IsValid(UsageSnapshot? s) =>
        s is not null
        && s.SchemaVersion == UsageSnapshot.CurrentSchemaVersion
        && s.Source == UsageSnapshot.StatusLineSource
        && IsValid(s.FiveHour)
        && IsValid(s.SevenDay);

    private static bool IsValid(QuotaWindow? w) =>
        w is null || (double.IsFinite(w.UsedPercentage) && w.UsedPercentage is >= 0 and <= 100);
}
