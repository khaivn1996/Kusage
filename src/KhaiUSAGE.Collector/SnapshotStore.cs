using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KhaiUSAGE.Collector;

/// <summary>
/// Reads and atomically writes usage.json. Writes go to a temp file in the same directory,
/// are flushed to disk, then moved over the target, so a crash or power loss never leaves a
/// half-written usage.json. A per-directory named mutex serialises concurrent Collectors.
/// </summary>
internal sealed class SnapshotStore(string directory)
{
    public const string FileName = "usage.json";
    private const string TempPrefix = "usage.json.";
    private const string TempSuffix = ".tmp";

    public string FilePath => Path.Combine(directory, FileName);

    public UsageSnapshot? TryRead()
    {
        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            var snapshot = JsonSerializer.Deserialize(bytes, SnapshotJsonContext.Default.UsageSnapshot);
            return IsValid(snapshot) ? snapshot : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Write(UsageSnapshot snapshot)
    {
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, TempPrefix + Guid.NewGuid().ToString("N") + TempSuffix);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, snapshot, SnapshotJsonContext.Default.UsageSnapshot);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Read-merge-write under a cross-process lock. Returns the snapshot now on disk (or null).</summary>
    public UsageSnapshot? Update(Func<UsageSnapshot?, UsageSnapshot?> merge, TimeSpan lockTimeout)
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
            var existing = TryRead();
            var merged = merge(existing);
            if (merged is null) return existing;
            Write(merged);
            return merged;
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

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
