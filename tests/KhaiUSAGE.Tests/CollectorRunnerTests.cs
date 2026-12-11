using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

public class CollectorRunnerTests
{
    [Fact]
    public void ValidPayload_WritesSnapshot_AndPrintsUsage()
    {
        using var dir = new TempDir();

        var line = CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13, sevenDayUsed: 7)), dir.Path, Now);

        Assert.Equal("5h 13% | 7d 7%", line);
        var snapshot = new SnapshotStore(dir.Path).TryRead();
        Assert.Equal(13, snapshot!.FiveHour!.UsedPercentage);
        Assert.Equal(7, snapshot.SevenDay!.UsedPercentage);
    }

    [Fact]
    public void SensitiveFields_NeverPersisted()
    {
        using var dir = new TempDir();

        CollectorRunner.Run(Bytes(Full()), dir.Path, Now);

        foreach (var file in Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("SECRET", text);
            Assert.DoesNotContain("cwd", text);
            Assert.DoesNotContain("session", text);
            Assert.DoesNotContain("transcript", text);
            Assert.DoesNotContain("workspace", text);
            Assert.DoesNotContain("cost", text);
        }
    }

    [Fact]
    public void FirstInvocationWithoutQuota_DoesNotOverwriteSnapshot()
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13)), dir.Path, Now);
        var before = File.ReadAllText(new SnapshotStore(dir.Path).FilePath);

        var line = CollectorRunner.Run(Bytes(WithoutRateLimits), dir.Path, Now.AddMinutes(1));

        Assert.Equal(before, File.ReadAllText(new SnapshotStore(dir.Path).FilePath));
        Assert.Equal("5h 13% | 7d 7%", line);
    }

    [Fact]
    public void NoQuotaAndNoSnapshot_PrintsNoData_WritesNothing()
    {
        using var dir = new TempDir();

        var line = CollectorRunner.Run(Bytes(WithoutRateLimits), dir.Path, Now);

        Assert.Equal("KhaiUSAGE: no quota data", line);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void InvalidJson_KeepsSnapshot()
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13)), dir.Path, Now);
        var before = File.ReadAllText(new SnapshotStore(dir.Path).FilePath);

        CollectorRunner.Run(Bytes("{ broken"), dir.Path, Now.AddMinutes(1));

        Assert.Equal(before, File.ReadAllText(new SnapshotStore(dir.Path).FilePath));
    }

    [Fact]
    public void OnlyOneWindowKnown_PrintsUnknownForOther()
    {
        using var dir = new TempDir();
        var json = WithRateLimits("{\"seven_day\":" + Window("7.25", SevenDayResetEpoch.ToString()) + "}");

        Assert.Equal("5h ? | 7d 7%", CollectorRunner.Run(Bytes(json), dir.Path, Now));
    }

    [Fact]
    public void OversizedInput_IsRejected_WithoutThrowing()
    {
        using var dir = new TempDir();
        var huge = new byte[CollectorRunner.MaxInputBytes + 1];

        Assert.Equal("KhaiUSAGE: no quota data", CollectorRunner.Run(huge, dir.Path, Now));
    }

    [Fact]
    public void UnwritableDataDirectory_DoesNotThrow()
    {
        using var dir = new TempDir();
        var blocker = Path.Combine(dir.Path, "file-not-dir");
        File.WriteAllText(blocker, "x");

        var line = CollectorRunner.Run(Bytes(Full()), blocker, Now);

        Assert.Equal("KhaiUSAGE: error", line);
    }

    // The production lock wait (2 s) is a per-invocation budget, not a guarantee that 40 queued writers, each
    // flushing to disk, all get through: on a loaded CI disk the last ones time out, are (correctly) dropped, and
    // the highest value never lands. This test is about serialisation and the merge rule, so it waits generously;
    // the timeout path itself is covered by LockNotAcquired_ReturnsError_AndWritesNothing.
    private static readonly TimeSpan GenerousLockTimeout = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task ConcurrentCollectors_LeaveValidSnapshot_WithHighestUsageOfSameWindow()
    {
        using var dir = new TempDir();
        var values = Enumerable.Range(1, 40).ToArray();

        var lines = await Task.WhenAll(values.Select(v => Task.Run(() =>
            CollectorRunner.Run(Bytes(Full(fiveHourUsed: v, sevenDayUsed: v)), dir.Path, Now.AddMilliseconds(v),
                GenerousLockTimeout))));

        Assert.DoesNotContain(CollectorRunner.ErrorLine, lines);
        var snapshot = new SnapshotStore(dir.Path).TryRead();
        Assert.NotNull(snapshot);
        Assert.Equal(40, snapshot.FiveHour!.UsedPercentage);
        Assert.Equal(40, snapshot.SevenDay!.UsedPercentage);
        Assert.Equal([SnapshotStore.FileName], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(10)] // must not replace the unreadable 30 with a lower value
    [InlineData(50)] // nothing is merged against "no snapshot" while one exists, even upwards
    public void ExistingSnapshotUnreadable_ForWholeRun_ReturnsError_AndWritesNothing(double incoming)
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 30, sevenDayUsed: 30)), dir.Path, Now);
        var path = new SnapshotStore(dir.Path).FilePath;
        var before = File.ReadAllBytes(path);

        string line;
        // Like an AV scanner or backup tool: no read sharing, but delete sharing, so a replace could still succeed.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Write | FileShare.Delete))
        {
            line = CollectorRunner.Run(Bytes(Full(fiveHourUsed: incoming, sevenDayUsed: incoming)), dir.Path,
                Now.AddMinutes(1), GenerousLockTimeout);
        }

        Assert.Equal(CollectorRunner.ErrorLine, line);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal([SnapshotStore.FileName], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(50)] // a higher value is dropped, not written without the lock
    [InlineData(10)] // a lower value can never replace the stored one
    public void LockNotAcquired_ReturnsError_AndWritesNothing(double incoming)
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 30, sevenDayUsed: 30)), dir.Path, Now);
        var store = new SnapshotStore(dir.Path);
        var before = File.ReadAllText(store.FilePath);

        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Exception? holderError = null;
        var holder = new Thread(() =>
        {
            // An exception escaping a raw Thread would crash the test host: record it and assert on it instead.
            try
            {
                store.Update(_ =>
                {
                    holding.Set();
                    release.Wait();
                    return null; // write nothing
                }, TimeSpan.FromSeconds(30));
            }
            catch (Exception e)
            {
                holderError = e;
            }
            finally
            {
                holding.Set(); // never leave the test waiting if Update failed before calling merge
            }
        });
        holder.Start();
        try
        {
            Assert.True(holding.Wait(TimeSpan.FromSeconds(30)));
            Assert.Null(holderError);

            var line = CollectorRunner.Run(Bytes(Full(fiveHourUsed: incoming, sevenDayUsed: incoming)), dir.Path,
                Now.AddMinutes(1), TimeSpan.FromMilliseconds(100));

            Assert.Equal(CollectorRunner.ErrorLine, line);
            Assert.Equal(before, File.ReadAllText(store.FilePath));
            Assert.Equal([SnapshotStore.FileName], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
        }
        finally
        {
            release.Set();
            holder.Join();
        }
        Assert.Null(holderError); // releasing the lock must not have failed either
    }
}
