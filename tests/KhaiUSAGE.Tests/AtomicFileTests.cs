using System.Text;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.Tests;

public class AtomicFileTests
{
    private static void Put(Stream s, string text) => s.Write(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Write_CreatesFile_AndDirectory()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "sub", "deeper", "a.json");

        var committed = AtomicFile.Write(target, s => Put(s, "hello"));

        Assert.True(committed);
        Assert.Equal("hello", File.ReadAllText(target));
    }

    [Fact]
    public void Write_ReplacesExisting()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");

        Assert.True(AtomicFile.Write(target, s => Put(s, "new")));

        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    public void Write_LeavesNoTempFiles()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");

        AtomicFile.Write(target, s => Put(s, "new"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));

        Assert.Throws<InvalidOperationException>(() =>
            AtomicFile.Write(target, s =>
            {
                Put(s, "partial");
                throw new InvalidOperationException("boom");
            }));

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void BeforeCommitFalse_Aborts_TargetUnchanged_NoTemp()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");

        var committed = AtomicFile.Write(target, s => Put(s, "new"), beforeCommit: () => false);

        Assert.False(committed);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void Write_SucceedsWhileReaderHoldsTarget()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");

        using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(AtomicFile.Write(target, s => Put(s, "new")));

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    // Claude Code re-reads settings.json whenever it changes and opens it WITHOUT FileShare.Delete;
    // ReplaceFile then fails with ERROR_UNABLE_TO_REMOVE_REPLACED (1175) for a few milliseconds.
    private static FileStream OpenWithoutDeleteShare(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    [Fact]
    public void Write_RetriesWhileAnotherReaderBrieflyBlocksReplace()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");
        var reader = OpenWithoutDeleteShare(target);
        var attempts = 0;
        Thread? releaser = null;

        // The reader is still open at the first commit attempt and leaves 250 ms after it, well inside the retry
        // budget. A dedicated thread, not Task.Run/Task.Delay: on a busy ThreadPool (4-core CI runner) the pool
        // could release the reader seconds late, which is the "never releases" case tested below, not this one.
        var committed = AtomicFile.Write(target, s => Put(s, "new"), beforeCommit: () =>
        {
            if (++attempts == 1)
            {
                releaser = new Thread(() => { Thread.Sleep(250); reader.Dispose(); }) { IsBackground = true };
                releaser.Start();
            }
            return true;
        });
        releaser!.Join();

        Assert.True(committed);
        Assert.True(attempts > 1, "the first commit attempt should have hit the reader's lock and been retried");
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void Write_ReaderNeverReleases_ThrowsAfterRetries_TargetUnchanged_NoTemp()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");
        var started = System.Diagnostics.Stopwatch.StartNew();

        using (OpenWithoutDeleteShare(target))
        {
            Assert.ThrowsAny<IOException>(() => AtomicFile.Write(target, s => Put(s, "new")));
        }

        Assert.InRange(started.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void Write_RechecksBeforeCommitOnEveryRetry()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(target, "old");
        var reader = OpenWithoutDeleteShare(target);
        var calls = 0;

        // First check passes while the reader blocks the replace; the reader then leaves and the file
        // "changes", so the re-check on the retry must abort instead of committing.
        var committed = AtomicFile.Write(target, s => Put(s, "new"), beforeCommit: () =>
        {
            calls++;
            if (calls == 1) return true;
            reader.Dispose();
            return false;
        });

        Assert.False(committed);
        Assert.Equal(2, calls);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }
}
