using KhaiUSAGE.App.Services;
using KhaiUSAGE.Collector;
using Xunit;

namespace KhaiUSAGE.Tests;

public sealed class SnapshotMonitorTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly TempDir _dir = new();
    private readonly List<SnapshotMonitor> _monitors = [];

    private static UsageSnapshot Snap(double fiveHour) => new()
    {
        UpdatedAtUtc = TestPayloads.Now,
        FiveHour = new QuotaWindow(fiveHour, TestPayloads.Now.AddHours(3), TestPayloads.Now),
        SevenDay = new QuotaWindow(7, TestPayloads.Now.AddDays(5), TestPayloads.Now),
    };

    private SnapshotMonitor Create(string? dir = null)
    {
        var m = new SnapshotMonitor(dir ?? _dir.Path, TimeSpan.FromMilliseconds(50));
        _monitors.Add(m);
        return m;
    }

    private static Task<bool> WaitFor(SnapshotMonitor m, Func<SnapshotMonitor, bool> condition)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler()
        {
            if (condition(m)) tcs.TrySetResult(true);
        }
        m.Changed += Handler;
        if (condition(m)) tcs.TrySetResult(true);
        return Task.WhenAny(tcs.Task, Task.Delay(Timeout)).ContinueWith(t =>
        {
            m.Changed -= Handler;
            return tcs.Task.IsCompletedSuccessfully;
        });
    }

    private void WriteSnapshot(double fiveHour) => new SnapshotStore(_dir.Path).Write(Snap(fiveHour));

    public void Dispose()
    {
        foreach (var m in _monitors) m.Dispose();
        _dir.Dispose();
    }

    [Fact]
    public void Start_ReadsExisting()
    {
        WriteSnapshot(42);
        var m = Create();
        var raised = 0;
        m.Changed += () => Interlocked.Increment(ref raised);

        m.Start();

        Assert.NotNull(m.Current);
        Assert.Equal(42, m.Current!.FiveHour!.UsedPercentage);
        Assert.Null(m.LastReadErrorUtc);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task WriteAfterStart_RaisesChanged_WithNewValue()
    {
        WriteSnapshot(10);
        var m = Create();
        m.Start();

        var wait = WaitFor(m, x => x.Current?.FiveHour?.UsedPercentage == 77);
        WriteSnapshot(77);

        Assert.True(await wait);
        Assert.Equal(77, m.Current!.FiveHour!.UsedPercentage);
    }

    [Fact]
    public async Task WriteWhenNoFile_RaisesChanged()
    {
        var m = Create();
        m.Start();
        Assert.Null(m.Current);

        var wait = WaitFor(m, x => x.Current is not null);
        WriteSnapshot(5);

        Assert.True(await wait);
    }

    [Fact]
    public async Task CorruptFile_KeepsLastGood_SetsLastReadError()
    {
        WriteSnapshot(33);
        var m = Create();
        m.Start();

        var wait = WaitFor(m, x => x.LastReadErrorUtc is not null);
        File.WriteAllText(Path.Combine(_dir.Path, SnapshotStore.FileName), "{ not json");

        Assert.True(await wait);
        Assert.Equal(33, m.Current!.FiveHour!.UsedPercentage);

        var recovered = WaitFor(m, x => x.LastReadErrorUtc is null && x.Current?.FiveHour?.UsedPercentage == 88);
        WriteSnapshot(88);
        Assert.True(await recovered);
    }

    [Fact]
    public async Task DeletedFile_CurrentBecomesNull()
    {
        WriteSnapshot(20);
        var m = Create();
        m.Start();
        Assert.NotNull(m.Current);

        var wait = WaitFor(m, x => x.Current is null);
        File.Delete(Path.Combine(_dir.Path, SnapshotStore.FileName));

        Assert.True(await wait);
        Assert.Null(m.LastReadErrorUtc);
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotCrash_LaterSubscriberStillNotified()
    {
        var m = Create();
        m.Start();
        m.Changed += () => throw new InvalidOperationException("subscriber failure");

        // Handler 1 throws on the timer thread; without a guard the process would crash.
        WriteSnapshot(15);
        await Task.Delay(300);
        Assert.Equal(15, m.Current!.FiveHour!.UsedPercentage);

        var good = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m.Changed += () => good.TrySetResult();
        WriteSnapshot(16);

        Assert.Same(good.Task, await Task.WhenAny(good.Task, Task.Delay(Timeout)));
        Assert.Equal(16, m.Current!.FiveHour!.UsedPercentage);
    }

    [Fact]
    public void Refresh_PicksUpChangeSynchronously()
    {
        var m = Create();
        m.Start();
        WriteSnapshot(61);

        m.Refresh();

        Assert.Equal(61, m.Current!.FiveHour!.UsedPercentage);
    }

    [Fact]
    public void MissingDirectory_StartDoesNotThrow()
    {
        var missing = Path.Combine(_dir.Path, "nested", "KhaiUSAGE");
        var m = Create(missing);

        m.Start();

        Assert.True(Directory.Exists(missing));
        Assert.Null(m.Current);
        Assert.Null(m.LastReadErrorUtc);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }

    /// <summary>Windows keeps a deleted directory "delete pending" until the old watcher's handle is closed.</summary>
    private static bool TryCreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public async Task DataDirectoryDeletedAndRecreated_RecoverWatchesAgain()
    {
        var dir = Path.Combine(_dir.Path, "data");
        var store = new SnapshotStore(dir);
        var m = Create(dir);
        m.Start();
        Assert.True(m.IsRunning);
        store.Write(Snap(10));
        Assert.True(await WaitFor(m, x => x.Current?.FiveHour?.UsedPercentage == 10));

        Directory.Delete(dir, recursive: true);
        Assert.True(await Eventually(() => !m.IsRunning), "deletion not noticed");
        Assert.True(await Eventually(() => TryCreateDirectory(dir)), "directory could not be recreated");
        store.Write(Snap(55));

        m.Recover();

        Assert.True(m.IsRunning);
        Assert.Equal(55, m.Current!.FiveHour!.UsedPercentage);

        // The new watcher picks up later writes without another Recover().
        var wait = WaitFor(m, x => x.Current?.FiveHour?.UsedPercentage == 66);
        store.Write(Snap(66));
        Assert.True(await wait);
    }

    [Fact]
    public void StartFailed_RecoverStartsLater()
    {
        var blocker = Path.Combine(_dir.Path, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var dir = Path.Combine(blocker, "data");
        var m = Create(dir);

        Assert.ThrowsAny<IOException>(m.Start);
        Assert.False(m.IsRunning);
        m.Recover(); // still impossible: must not throw
        Assert.False(m.IsRunning);

        File.Delete(blocker);
        Directory.CreateDirectory(dir);
        new SnapshotStore(dir).Write(Snap(44));

        m.Recover();

        Assert.True(m.IsRunning);
        Assert.Equal(44, m.Current!.FiveHour!.UsedPercentage);
    }

    [Fact]
    public void Recover_WhenRunning_KeepsWatcher_AndAfterDispose_DoesNothing()
    {
        var m = Create();
        m.Start();
        m.Recover();
        Assert.True(m.IsRunning);

        m.Dispose();
        Assert.False(m.IsRunning);
        m.Recover();
        Assert.False(m.IsRunning);
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var m = Create();
        m.Start();
        m.Dispose();
        m.Dispose();
    }
}
