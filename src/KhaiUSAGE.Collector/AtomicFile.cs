namespace KhaiUSAGE.Collector;

/// <summary>
/// Crash-safe file write: content goes to a temp file in the same directory, is flushed to disk,
/// then swapped over the target so readers never observe a half-written file.
/// </summary>
public static class AtomicFile
{
    // Win32 errors that only mean "someone has the target open right now without FILE_SHARE_DELETE".
    // Claude Code re-reads settings.json whenever it changes, so ReplaceFile can briefly fail with these.
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorUnableToRemoveReplaced = 1175;

    /// <summary>Waits between commit attempts (about 1.5 s in total) while the target is briefly locked.</summary>
    private static readonly int[] RetryDelaysMs = [50, 100, 200, 400, 800];

    /// <summary>
    /// Writes <paramref name="targetPath"/> atomically. Returns false (target untouched, temp deleted)
    /// when <paramref name="beforeCommit"/> is supplied and returns false; true once committed.
    /// When another process briefly holds the target open without delete sharing, the commit is
    /// retried a few times and <paramref name="beforeCommit"/> is evaluated again before every attempt.
    /// Exceptions propagate; the temp file is always removed.
    /// </summary>
    public static bool Write(string targetPath, Action<Stream> writeContent, Func<bool>? beforeCommit = null)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(targetPath))!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                writeContent(stream);
                stream.Flush(flushToDisk: true);
            }

            for (var attempt = 0; ; attempt++)
            {
                if (beforeCommit is not null && !beforeCommit()) return false;
                try
                {
                    Commit(temp, targetPath);
                    return true;
                }
                catch (IOException e) when (attempt < RetryDelaysMs.Length && IsTransientLock(e))
                {
                    Thread.Sleep(RetryDelaysMs[attempt]);
                }
            }
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Commit(string temp, string targetPath)
    {
        if (File.Exists(targetPath))
        {
            // ReplaceFile tolerates readers that opened the target with FileShare.Delete; MoveFileEx(REPLACE_EXISTING) does not.
            try
            {
                File.Replace(temp, targetPath, destinationBackupFileName: null);
            }
            catch (FileNotFoundException) when (File.Exists(temp))
            {
                File.Move(temp, targetPath); // target vanished between the check and the replace
            }
        }
        else
        {
            File.Move(temp, targetPath);
        }
    }

    // ERROR_UNABLE_TO_REMOVE_REPLACED leaves both files as they were, so a retry is safe; the
    // "unable to move replacement" errors (1176/1177) can leave the target renamed and are not retried.
    private static bool IsTransientLock(IOException e) =>
        (e.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation or ErrorUnableToRemoveReplaced;
}
